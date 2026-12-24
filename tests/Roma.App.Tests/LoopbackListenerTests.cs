using System.Net;
using System.Net.Sockets;
using System.Text;
using Roma.App.SignIn;
using Xunit;

namespace Roma.App.Tests;

/// <summary>The address the browser comes back to, asked the way browsers and other programs ask it.</summary>
public sealed class LoopbackListenerTests : IDisposable
{
    private readonly LoopbackListener _listener = new();
    private readonly HttpClient _browser = new();

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _browser.Dispose();
        _listener.Dispose();
    }

    private Task<string> Wait() => _listener.WaitForCode("the-state", TimeSpan.FromMinutes(5), TimeProvider.System, Stop);

    private async Task<(HttpStatusCode Status, string Page)> Get(string pathAndQuery)
    {
        var reply = await _browser.GetAsync(new Uri(_listener.Address, pathAndQuery), Stop);
        Assert.Equal("text/html", reply.Content.Headers.ContentType!.MediaType);
        Assert.True(reply.Headers.CacheControl!.NoStore);
        return (reply.StatusCode, await reply.Content.ReadAsStringAsync(Stop));
    }

    [Fact]
    public void It_listens_on_this_computer_only_and_on_a_new_port_each_time()
    {
        using var other = new LoopbackListener();

        Assert.Equal("127.0.0.1", _listener.Address.Host);
        Assert.NotEqual(_listener.Address.Port, other.Address.Port);
    }

    [Fact]
    public async Task The_browser_gets_a_plain_page_and_the_app_gets_the_code_once()
    {
        var waiting = Wait();

        var (status, page) = await Get("/?code=a%2Bb%20c&state=the-state");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("You can close this tab", page);
        Assert.DoesNotContain("a+b", page);
        Assert.Equal("a+b c", await waiting);
        await Assert.ThrowsAsync<HttpRequestException>(() => Get("/?code=again&state=the-state"));
    }

    [Theory]
    [InlineData("/?code=wrong&state=another-state")]
    [InlineData("/?code=wrong")]
    [InlineData("/?code=wrong&state=the-state&state=the-state")]
    [InlineData("/elsewhere?code=wrong&state=the-state")]
    [InlineData("/?error=access_denied")]
    [InlineData("/favicon.ico")]
    public async Task A_request_without_the_state_of_this_sign_in_changes_nothing(string request)
    {
        var waiting = Wait();

        Assert.Equal(HttpStatusCode.NotFound, (await Get(request)).Status);
        Assert.False(waiting.IsCompleted);

        await Get("/?code=right&state=the-state");
        Assert.Equal("right", await waiting);
    }

    [Fact]
    public async Task An_error_from_the_server_ends_the_wait()
    {
        var waiting = Wait();

        Assert.Contains("did not finish", (await Get("/?error=access_denied&state=the-state")).Page);

        Assert.Equal("The server did not finish the sign-in. Try again.", (await Assert.ThrowsAsync<SignInException>(() => waiting)).Message);
    }

    [Fact]
    public async Task Silent_broken_and_oversized_connections_do_not_block_the_browser()
    {
        var waiting = Wait();
        using var silent = await Connect();
        using var broken = await Connect();
        await broken.GetStream().WriteAsync("hello\r\n\r\n"u8.ToArray(), Stop);
        using var post = await Connect();
        await post.GetStream().WriteAsync("POST /?code=wrong&state=the-state HTTP/1.1\r\n\r\n"u8.ToArray(), Stop);
        using var oversized = await Connect();
        await oversized.GetStream().WriteAsync(Encoding.ASCII.GetBytes("GET /" + new string('a', 16 * 1024 - 5)), Stop);
        using var gone = await Connect();
        gone.Close();

        await Get("/?code=right&state=the-state");

        Assert.Equal("right", await waiting);
    }

    [Fact]
    public async Task A_connection_that_is_reset_before_it_is_taken_does_not_end_the_wait()
    {
        var resets = 2;
        using var listener = new LoopbackListener((real, stop) => resets-- > 0
            ? ValueTask.FromException<TcpClient>(new SocketException((int)SocketError.ConnectionReset))
            : real.AcceptTcpClientAsync(stop));
        var waiting = listener.WaitForCode("the-state", TimeSpan.FromSeconds(10), TimeProvider.System, Stop);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        using var reply = await _browser.GetAsync(new Uri(listener.Address, "/?code=right&state=the-state"), limit.Token);

        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        Assert.Equal("right", await waiting);
    }

    [Fact]
    public async Task A_request_that_arrives_in_pieces_is_read_whole()
    {
        var waiting = Wait();
        using var slow = await Connect();
        foreach (var piece in new[] { "GET /?code=right&st", "ate=the-state HTTP/1.1\r\nHost: x\r", "\n\r\n" })
        {
            await slow.GetStream().WriteAsync(Encoding.ASCII.GetBytes(piece), Stop);
            await Task.Delay(20, Stop);
        }

        Assert.Equal("right", await waiting);
    }

    private async Task<TcpClient> Connect()
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _listener.Address.Port, Stop);
        return client;
    }
}
