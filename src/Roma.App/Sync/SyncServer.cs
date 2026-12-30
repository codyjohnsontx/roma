using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Roma.Core.Sync;

namespace Roma.App.Sync;

/// <summary>The server gave no answer, or one that says it is starting or has a problem. The same request can be sent again later.</summary>
/// <param name="isOffline">The server could not be reached at all.</param>
public sealed class SyncUnreachableException(bool isOffline, Exception? inner = null) : Exception("The server could not be asked.", inner)
{
    public bool IsOffline { get; } = isOffline;
}

/// <summary>The server does not accept the access token.</summary>
public sealed class SyncUnauthorizedException() : Exception("The server did not accept the access token.");

/// <summary>The server refused the request and changed nothing.</summary>
public sealed class SyncRefusedException(SyncError error) : Exception(error.Message)
{
    public SyncError Error { get; } = error;
}

/// <summary>The sync routes of Roma's server. The Server section of the README describes them.</summary>
public sealed class SyncServer(HttpClient http)
{
    /// <exception cref="SyncUnreachableException">Nobody knows whether the rows were stored. Sending them again is safe.</exception>
    /// <exception cref="SyncUnauthorizedException">Nothing was stored.</exception>
    /// <exception cref="SyncRefusedException">Nothing was stored.</exception>
    public async Task Push(string token, PushRequest push, CancellationToken cancel)
    {
        var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(push, SyncJson.Options));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var reply = await Send(token, new HttpRequestMessage(HttpMethod.Post, "sync/push") { Content = content }, cancel);
        if (reply.StatusCode != HttpStatusCode.NoContent)
        {
            // Only Roma's server answers 204. Another success is from something in front of it, such as the host's page while it starts.
            throw new SyncUnreachableException(isOffline: false);
        }
    }

    /// <summary>
    /// Fetches a page of rows. With it comes the time on the server's clock when it sent the answer, from the answer's Date header,
    /// or null when the answer has none that can be read.
    /// </summary>
    /// <exception cref="SyncUnreachableException">The server could not be asked.</exception>
    /// <exception cref="SyncUnauthorizedException">The access token is not accepted.</exception>
    /// <exception cref="SyncRefusedException">The server refused the request.</exception>
    public async Task<(PullReply Page, DateTimeOffset? SentAt)> Pull(string token, long since, CancellationToken cancel)
    {
        using var reply = await Send(token, new HttpRequestMessage(HttpMethod.Get, string.Create(null, $"sync/pull?since={since}")), cancel);
        try
        {
            var page = JsonSerializer.Deserialize<PullReply>(await reply.Content.ReadAsByteArrayAsync(CancellationToken.None), SyncJson.Options) ?? throw new JsonException();
            // Only now is the answer known to be from Roma's server and not from something in front of it.
            return (page, reply.Headers.Date);
        }
        catch (JsonException e)
        {
            throw new SyncUnreachableException(isOffline: false, e);
        }
    }

    /// <summary>Returns the whole reply when it says that the request worked.</summary>
    private async Task<HttpResponseMessage> Send(string token, HttpRequestMessage request, CancellationToken cancel)
    {
        using (request)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage reply;
            try
            {
                reply = await http.SendAsync(request, cancel);
            }
            catch (HttpRequestException e)
            {
                throw new SyncUnreachableException(isOffline: true, e);
            }
            catch (OperationCanceledException e) when (!cancel.IsCancellationRequested)
            {
                throw new SyncUnreachableException(isOffline: false, e);
            }

            if (reply.IsSuccessStatusCode)
            {
                return reply;
            }

            using (reply)
            {
                throw reply.StatusCode == HttpStatusCode.Unauthorized
                    ? new SyncUnauthorizedException()
                    : await ReadError(reply) is { } error ? new SyncRefusedException(error) : new SyncUnreachableException(isOffline: false);
            }
        }
    }

    /// <summary>Why the server refused, or null when the answer is not from Roma's server, such as the host's own error page.</summary>
    private static async Task<SyncError?> ReadError(HttpResponseMessage reply)
    {
        if ((int)reply.StatusCode is < 400 or >= 500)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<SyncError>(await reply.Content.ReadAsByteArrayAsync(CancellationToken.None), SyncJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
