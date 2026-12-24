using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Roma.App.SignIn;
using Xunit;

namespace Roma.App.Tests;

/// <summary>
/// The sign-in routes of Roma's server, in this process and with its rules: PKCE, codes that work once, and refresh
/// tokens that work once and end the sign-in when used again. It also plays the browser of a person who signs in.
/// </summary>
internal sealed class FakeServer : HttpMessageHandler
{
    public static readonly Uri Address = new("https://roma.test/");
    public const string Person = "ana@example.com";

    // Each code with the challenge and the redirect address it was asked with.
    private readonly Dictionary<string, (string Challenge, string Redirect)> _codes = [];
    private readonly HashSet<string> _used = [];
    private int _tokens;

    /// <summary>The path of every request, in order.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>The one refresh token that works now, or null when there is no sign-in.</summary>
    public string? RefreshToken { get; private set; }

    /// <summary>Every token given out. None of them may show up in a text or a file.</summary>
    public List<string> Secrets { get; } = [];

    /// <summary>The email in the identity token. Null leaves out the claim.</summary>
    public string? Email { get; set; } = Person;

    /// <summary>When set, requests to these paths fail as if there were no network.</summary>
    public HashSet<string> Offline { get; } = [];

    /// <summary>When set, requests to these paths are handled and then the reply is lost.</summary>
    public HashSet<string> LoseReply { get; } = [];

    /// <summary>When set, answers a path with this instead.</summary>
    public Dictionary<string, (HttpStatusCode Status, string Body)> Answers { get; } = [];

    /// <summary>When set, requests to the token route wait for it.</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>When set, requests to the revoke route wait for it.</summary>
    public TaskCompletionSource? HoldRevoke { get; set; }

    public int Refreshes { get; private set; }

    /// <summary>Every token the app asked to end.</summary>
    public List<string> Revoked { get; } = [];

    /// <summary>Checks the page the app opens and returns where the server would send the browser next.</summary>
    public Uri Approve(Uri page)
    {
        Assert.Equal("https://roma.test/connect/authorize", page.GetLeftPart(UriPartial.Path));
        var query = HttpUtility.ParseQueryString(page.Query);
        Assert.Equal("roma-desktop", query["client_id"]);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("openid email offline_access", query["scope"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Matches("^http://127\\.0\\.0\\.1:[0-9]+/$", query["redirect_uri"]);
        Assert.Equal(43, query["state"]!.Length);
        Assert.Equal(43, query["code_challenge"]!.Length);
        var code = $"code-{++_tokens}";
        Secrets.Add(code);
        _codes[code] = (query["code_challenge"]!, query["redirect_uri"]!);
        return new Uri($"{query["redirect_uri"]}?code={code}&state={query["state"]}&iss=https%3A%2F%2Froma.test%2F");
    }

    /// <summary>A browser in which the person finishes the sign-in at once. Like a real one, it opens and leaves the app to go on.</summary>
    public Task<bool> Browser(Uri page)
    {
        var back = Approve(page);
        _ = Task.Run(async () =>
        {
            using var http = new HttpClient();
            await http.GetAsync(back);
        });
        return Task.FromResult(true);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Assert.Equal(Address.Host, request.RequestUri!.Host);
        var path = request.RequestUri.AbsolutePath;
        var hold = path == "/connect/token" ? Hold : path == "/connect/revoke" ? HoldRevoke : null;
        lock (Requests)
        {
            Requests.Add(path);
        }

        if (Offline.Contains(path) || Offline.Contains("*"))
        {
            throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused");
        }

        var form = request.Content is null ? [] : HttpUtility.ParseQueryString(await request.Content.ReadAsStringAsync(cancel));
        if (hold is not null)
        {
            await hold.Task.WaitAsync(cancel);
        }

        var (status, body) = Answers.TryGetValue(path, out var answer) ? answer : path switch
        {
            "/health" => (HttpStatusCode.OK, """{"status":"ok"}"""),
            "/connect/token" => Token(form["client_id"], form["grant_type"], form),
            "/connect/revoke" => Revoke(form["client_id"], form["token"]!),
            "/sync/push" => (HttpStatusCode.NoContent, ""),
            "/sync/pull" => (HttpStatusCode.OK, """{"rows":[],"serverVersion":0,"hasMore":false}"""),
            _ => (HttpStatusCode.NotFound, ""),
        };
        return LoseReply.Contains(path)
            ? throw new HttpRequestException(HttpRequestError.ResponseEnded, "The response ended prematurely.")
            : new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private (HttpStatusCode Status, string Body) Token(string? client, string? grant, System.Collections.Specialized.NameValueCollection form)
    {
        Assert.Equal("roma-desktop", client);
        if (grant == "authorization_code")
        {
            var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]!)));
            return _codes.Remove(form["code"]!, out var asked) && asked == (challenge, form["redirect_uri"]!) ? NewTokens() : Refused;
        }

        Assert.Equal("refresh_token", grant);
        Refreshes++;
        var token = form["refresh_token"]!;
        if (_used.Contains(token))
        {
            RefreshToken = null;
        }

        return token == RefreshToken ? NewTokens() : Refused;
    }

    private (HttpStatusCode Status, string Body) Revoke(string? client, string token)
    {
        Assert.Equal("roma-desktop", client);
        Revoked.Add(token);
        if (token == RefreshToken)
        {
            RefreshToken = null;
        }

        return (HttpStatusCode.OK, "{}");
    }

    /// <summary>
    /// Puts the last token back, as if the server had taken the refresh just before the sign-out: the case in which
    /// the app gets a new token for a sign-in the person has already ended.
    /// </summary>
    public void RestoreAfterRevoke() => RefreshToken = Secrets.Last(s => s.StartsWith("refresh-", StringComparison.Ordinal));

    private (HttpStatusCode Status, string Body) NewTokens()
    {
        if (RefreshToken is not null)
        {
            _used.Add(RefreshToken);
        }

        RefreshToken = $"refresh-{++_tokens}";
        var access = $"access-{_tokens}";
        var claims = Email is null ? """{"sub":"1"}""" : JsonSerializer.Serialize(new { sub = "1", email = Email });
        var identity = $"e30.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(claims))}.signature";
        Secrets.AddRange([RefreshToken, access, identity]);
        return (HttpStatusCode.OK, JsonSerializer.Serialize(new
        {
            access_token = access,
            token_type = "Bearer",
            expires_in = 3600,
            refresh_token = RefreshToken,
            id_token = identity,
        }));
    }

    private static (HttpStatusCode Status, string Body) Refused => (HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
}

/// <summary>Stands in for the system's keyring, which the tests never touch.</summary>
internal sealed class FakeTokenStore : ITokenStore
{
    private readonly SemaphoreSlim _lock = new(1);

    public string? Text { get; set; }
    public bool CannotRead { get; set; }
    public bool CannotWrite { get; set; }
    public bool CannotClear { get; set; }

    /// <summary>The texts written, oldest first.</summary>
    public List<string> Written { get; } = [];

    /// <summary>When set, reading waits for it, as for a person who has yet to unlock the keyring.</summary>
    public ManualResetEventSlim? HoldRead { get; set; }

    public string? Read()
    {
        HoldRead?.Wait();
        return CannotRead ? throw new TokenStoreException() : Text;
    }

    public void Write(string text)
    {
        if (CannotWrite)
        {
            throw new TokenStoreException();
        }

        Text = text;
        Written.Add(text);
    }

    public void Clear()
    {
        if (CannotClear)
        {
            throw new TokenStoreException();
        }

        Text = null;
    }

    public IDisposable? TryLock() => _lock.Wait(0) ? new Release(_lock) : null;

    private sealed class Release(SemaphoreSlim held) : IDisposable
    {
        public void Dispose() => held.Release();
    }
}
