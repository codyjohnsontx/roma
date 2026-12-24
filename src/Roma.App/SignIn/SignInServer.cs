using System.Buffers.Text;
using System.Net;
using System.Reflection;
using System.Text.Json;

namespace Roma.App.SignIn;

/// <summary>What the server gives for a finished sign-in or a refresh.</summary>
/// <param name="AccountId">The server's fixed id for the account, from the identity token, or null if the server left it out.</param>
/// <param name="Email">From the identity token, or null if the server left it out.</param>
public sealed record Tokens(string AccessToken, TimeSpan Lifetime, string RefreshToken, string? AccountId, string? Email)
{
    // Without this a record prints every value, and tokens must never reach a log.
    public override string ToString() => nameof(Tokens);
}

/// <summary>A sign-in or refresh that did not work. The message is shown to the person.</summary>
public class SignInException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The server clearly said that the code or refresh token is no longer good.</summary>
public sealed class SignInRefusedException() : SignInException("The server did not accept the sign-in. Try again.");

/// <summary>
/// The sign-in routes of Roma's server: OAuth's authorization code flow with PKCE for a public client.
/// The server allows only the client id, scopes and loopback redirect used here.
/// </summary>
public sealed class SignInServer
{
    public const string ClientId = "roma-desktop";
    private const string Scopes = "openid email offline_access";

    private readonly HttpClient _http;

    /// <param name="handler">Tests put a fake server here.</param>
    public SignInServer(Uri address, HttpMessageHandler? handler = null)
    {
        Address = address;
        // A redirect is never followed, so a token goes only to the address the app was built with.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = address,
            // The free host puts the server to sleep, and waking it takes about a minute.
            Timeout = TimeSpan.FromMinutes(2),
        };
    }

    /// <summary>The address this build was made with, or null for a build without sign-in.</summary>
    public static Uri? BuiltInAddress { get; } = ParseAddress(typeof(SignInServer).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RomaServerAddress").Value);

    public Uri Address { get; }

    /// <summary>For the other routes of the same server.</summary>
    internal HttpClient Http => _http;

    public static Uri? ParseAddress(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return Uri.TryCreate(text.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var address)
            && address.Scheme == Uri.UriSchemeHttps && address.Query == "" && address.Fragment == "" && address.UserInfo == ""
            ? address
            : throw new InvalidOperationException("RomaServerAddress must be empty or an address that starts with https://.");
    }

    /// <summary>The page the system browser opens.</summary>
    public Uri AuthorizeAddress(Uri redirect, string state, string challenge) => new(Address, "connect/authorize?" + string.Join('&',
        new (string Name, string Value)[]
        {
            ("client_id", ClientId),
            ("response_type", "code"),
            ("redirect_uri", redirect.AbsoluteUri),
            ("scope", Scopes),
            ("state", state),
            ("code_challenge", challenge),
            ("code_challenge_method", "S256"),
        }.Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value)}")));

    /// <exception cref="SignInException">The server refused the code or could not be asked.</exception>
    public Task<Tokens> Exchange(string code, string verifier, Uri redirect, CancellationToken cancel) =>
        GetTokens(cancel, ("grant_type", "authorization_code"), ("code", code), ("code_verifier", verifier), ("redirect_uri", redirect.AbsoluteUri));

    /// <summary>Trades a refresh token for new tokens. The server ends a sign-in whose refresh token is sent twice.</summary>
    /// <exception cref="SignInRefusedException">The sign-in has ended.</exception>
    /// <exception cref="SignInException">The server could not be asked, or its answer was lost.</exception>
    public async Task<Tokens> Refresh(string refreshToken)
    {
        // Wakes a sleeping server first. The refresh itself is then over in a moment, so closing the app or
        // losing the connection while the server wakes does not use up the token.
        using (var awake = await Send(new HttpRequestMessage(HttpMethod.Get, "health"), CancellationToken.None))
        {
            if (!awake.IsSuccessStatusCode)
            {
                throw NotUnderstood(awake.StatusCode);
            }
        }

        return await GetTokens(CancellationToken.None, ("grant_type", "refresh_token"), ("refresh_token", refreshToken));
    }

    /// <summary>Ends a sign-in on the server.</summary>
    /// <exception cref="SignInException">The server could not be asked.</exception>
    public async Task Revoke(string refreshToken)
    {
        using var reply = await Post("connect/revoke", CancellationToken.None, ("token", refreshToken), ("token_type_hint", "refresh_token"));
        // A token the server no longer accepts has nothing left to end.
        if (!reply.IsSuccessStatusCode && await ErrorCode(reply) is not ("invalid_token" or "invalid_grant"))
        {
            throw NotUnderstood(reply.StatusCode);
        }
    }

    private async Task<Tokens> GetTokens(CancellationToken cancel, params (string Name, string Value)[] form)
    {
        using var reply = await Post("connect/token", cancel, form);
        if (!reply.IsSuccessStatusCode)
        {
            // Only invalid_grant is about this sign-in. Anything else is trouble at the server, which can pass.
            throw await ErrorCode(reply) == "invalid_grant" ? new SignInRefusedException() : NotUnderstood(reply.StatusCode);
        }

        try
        {
            using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync(CancellationToken.None));
            var root = json.RootElement;
            var (accountId, email) = root.TryGetProperty("id_token", out var identity) ? ReadIdentity(identity.GetString()!) : default;
            return new Tokens(
                Required(root, "access_token"),
                TimeSpan.FromSeconds(root.GetProperty("expires_in").GetInt32()),
                Required(root, "refresh_token"),
                accountId,
                email);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // The cause is left out because a parser may quote the text it was given.
            throw NotUnderstood(reply.StatusCode);
        }
    }

    private static string Required(JsonElement json, string name) =>
        json.GetProperty(name).GetString() is { Length: > 0 } value ? value : throw new FormatException();

    /// <summary>
    /// The account id and the email in an identity token. The token comes straight from the server over HTTPS, so its signature
    /// proves nothing more (OpenID Connect Core 3.1.3.7). The email is only shown, never used to decide anything.
    /// </summary>
    private static (string? AccountId, string? Email) ReadIdentity(string identityToken)
    {
        var parts = identityToken.Split('.');
        if (parts.Length != 3)
        {
            throw new FormatException();
        }

        using var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
        return (Text("sub"), Text("email"));

        string? Text(string name) => claims.RootElement.TryGetProperty(name, out var value) ? value.GetString() : null;
    }

    private static async Task<string?> ErrorCode(HttpResponseMessage reply)
    {
        try
        {
            using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("error").GetString();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Not from the server itself, such as the host's own error page.
            return null;
        }
    }

    private Task<HttpResponseMessage> Post(string path, CancellationToken cancel, params (string Name, string Value)[] form) =>
        Send(new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new FormUrlEncodedContent(form.Append(("client_id", ClientId)).Select(f => KeyValuePair.Create(f.Item1, f.Item2))),
        }, cancel);

    /// <summary>Returns once the whole reply has arrived.</summary>
    private async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken cancel)
    {
        using (request)
        {
            try
            {
                return await _http.SendAsync(request, cancel);
            }
            catch (HttpRequestException e) when (e.HttpRequestError is
                HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError)
            {
                throw new SignInException("Roma could not reach the server.", e);
            }
            catch (HttpRequestException e)
            {
                throw new SignInException("The connection to the server was lost before its answer arrived.", e);
            }
            catch (OperationCanceledException e) when (!cancel.IsCancellationRequested)
            {
                throw new SignInException("The server did not answer in time.", e);
            }
        }
    }

    private static SignInException NotUnderstood(HttpStatusCode status) =>
        new($"The server has a problem right now (its answer was {(int)status}).");
}
