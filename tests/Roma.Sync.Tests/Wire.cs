using System.Net;
using System.Text;
using System.Text.Json;
using Roma.Core.Sync;

namespace Roma.Sync.Tests;

/// <summary>One computer's connection to the server, which a test can cut, slow down or answer itself.</summary>
internal sealed class Wire(HttpMessageHandler server) : DelegatingHandler(server)
{
    /// <summary>No request reaches the server.</summary>
    public bool IsCut { get; set; }

    /// <summary>The next request to this path reaches the server, and its answer is lost.</summary>
    public string? LoseReply { get; set; }

    /// <summary>
    /// Runs before a request goes on. An answer it returns is given instead of the server's.
    /// It runs on another thread than the screen.
    /// </summary>
    public Func<string, string, Task<HttpResponseMessage?>>? Before { get; set; }

    /// <summary>The path of each request, in order, with the pushed bodies.</summary>
    public List<(string Path, string Body)> Requests { get; } = [];

    public IEnumerable<PushRequest> Pushes =>
        Requests.Where(r => r.Path == "/sync/push").Select(r => JsonSerializer.Deserialize<PushRequest>(r.Body, SyncJson.Options)!);

    public static HttpResponseMessage Refusal(HttpStatusCode status, string error, RowMessage? row = null, string? field = null) => new(status)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(new SyncError(error, "Refused by the test.", row?.Table, row?.Id, field), SyncJson.Options), Encoding.UTF8, "application/json"),
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel);
        lock (Requests)
        {
            Requests.Add((path, body));
        }

        if (IsCut)
        {
            throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused");
        }

        if (Before is { } before && await before(path, body) is { } answer)
        {
            return answer;
        }

        var reply = await base.SendAsync(request, cancel);
        if (LoseReply == path)
        {
            LoseReply = null;
            reply.Dispose();
            throw new HttpRequestException(HttpRequestError.ResponseEnded, "The response ended prematurely.");
        }

        return reply;
    }
}
