using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web;

namespace Roma.App.SignIn;

/// <summary>
/// Waits on this computer for the browser to come back from a sign-in (RFC 8252). It listens on 127.0.0.1 only,
/// on a port the system picks, and takes one answer: the first one that carries the state of this sign-in.
/// </summary>
internal sealed class LoopbackListener : IDisposable
{
    private const int LongestRequest = 16 * 1024;

    // Browsers open spare connections and leave them silent.
    private static readonly TimeSpan RequestTime = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan AcceptRetry = TimeSpan.FromMilliseconds(50);

    // HttpListener cannot pick a free port by itself, so the little HTTP that is needed is done here.
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<TcpListener, CancellationToken, ValueTask<TcpClient>> _accept;
    private readonly TaskCompletionSource<string?> _code = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="accept">Takes the next connection. Tests use it to make that fail.</param>
    /// <exception cref="SocketException">This computer gave no port.</exception>
    public LoopbackListener(Func<TcpListener, CancellationToken, ValueTask<TcpClient>>? accept = null)
    {
        _accept = accept ?? ((listener, stop) => listener.AcceptTcpClientAsync(stop));
        _listener.Start();
        Address = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/");
    }

    /// <summary>Where the server sends the browser. Requests are held from the moment this exists.</summary>
    public Uri Address { get; }

    public void Dispose() => _listener.Dispose();

    /// <summary>The code the browser brings. Nothing is listening any more once this returns or throws.</summary>
    /// <exception cref="SignInException">The time ran out, or the server sent the browser back without a code.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancel"/> was used.</exception>
    public async Task<string> WaitForCode(string state, TimeSpan limit, TimeProvider time, CancellationToken cancel)
    {
        using var timeLimit = new CancellationTokenSource(limit, time);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeLimit.Token, cancel);
        try
        {
            _ = Accept(state, stop.Token);
            return await _code.Task.WaitAsync(stop.Token)
                ?? throw new SignInException("The server did not finish the sign-in. Try again.");
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new SignInException($"The sign-in was not finished within {limit.TotalMinutes:0} minutes. Try again.");
        }
        finally
        {
            Dispose();
            await stop.CancelAsync();
        }
    }

    private async Task Accept(string state, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                try
                {
                    _ = Answer(await _accept(_listener, stop), state, stop);
                }
                catch (SocketException)
                {
                    // That connection was reset before it was taken. The pause keeps an error that stays from filling a core.
                    await Task.Delay(AcceptRetry, stop);
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            // The wait is over.
        }
    }

    private async Task Answer(TcpClient connection, string state, CancellationToken stop)
    {
        using var _ = connection;
        using var time = CancellationTokenSource.CreateLinkedTokenSource(stop);
        time.CancelAfter(RequestTime);
        try
        {
            var stream = connection.GetStream();
            if (await ReadTarget(stream, time.Token) is not { } target)
            {
                return;
            }

            var parts = target.Split('?', 2);
            var query = HttpUtility.ParseQueryString(parts.Length > 1 ? parts[1] : "");
            // Anything else on this computer can also ask, so an answer without this sign-in's state changes nothing.
            var isOurs = parts[0] == "/" && query["state"] == state;
            var code = query["code"] is { Length: > 0 } value ? value : null;
            try
            {
                await stream.WriteAsync(Page(isOurs, code), time.Token);
            }
            finally
            {
                if (isOurs)
                {
                    _code.TrySetResult(code);
                }
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The browser closed this connection or left it silent. The next one may bring the answer.
        }
    }

    /// <summary>Reads a whole GET request and returns the address in it, or null if it is not one.</summary>
    private static async Task<string?> ReadTarget(NetworkStream stream, CancellationToken cancel)
    {
        var buffer = new byte[LongestRequest];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), cancel);
            if (read == 0)
            {
                return null;
            }

            length += read;
            if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) >= 0)
            {
                var line = Encoding.ASCII.GetString(buffer.AsSpan(0, buffer.AsSpan().IndexOf("\r\n"u8))).Split(' ');
                return line is ["GET", var target, _] ? target : null;
            }
        }

        return null;
    }

    private static byte[] Page(bool isOurs, string? code)
    {
        var (status, text) = (isOurs, code) switch
        {
            (true, not null) => ("200 OK", "Roma has what it needs. You can close this tab and go back to Roma."),
            (true, null) => ("200 OK", "The sign-in did not finish. You can close this tab and go back to Roma."),
            _ => ("404 Not Found", "Roma is not waiting for this page. You can close this tab."),
        };
        var body = $"""
            <!doctype html>
            <html lang="en">
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width">
            <meta name="color-scheme" content="light dark">
            <title>Roma</title>
            <p>{text}</p>
            </html>
            """;
        return Encoding.UTF8.GetBytes(
            $"HTTP/1.1 {status}\r\n" +
            "Content-Type: text/html; charset=utf-8\r\n" +
            $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n" +
            "Content-Security-Policy: default-src 'none'\r\n" +
            "Referrer-Policy: no-referrer\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n\r\n" +
            body);
    }
}
