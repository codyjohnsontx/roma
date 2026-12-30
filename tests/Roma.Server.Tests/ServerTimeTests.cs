using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Roma.Server.Tests;

/// <summary>
/// Every answer carries the server's time in its Date header. The app reads it there, to tell a person whose computer's
/// clock is far behind. The web server that Roma's server runs on writes the header, and the host the other tests use
/// leaves that web server out. So this test starts the real one, on a port that only this computer can reach.
/// </summary>
public sealed class ServerTimeTests : SyncTest
{
    [Fact]
    public async Task Every_answer_of_the_sync_routes_carries_the_servers_time()
    {
        await Sql($"""INSERT INTO "AllowedUser" ("Email") VALUES ({TestServer.Owner}) ON CONFLICT DO NOTHING""");
        var browser = SignInTests.Browser(Server);
        var token = SignInTests.Text(await SignInTests.Exchange(browser, await SignInTests.Code(browser)), "access_token");

        // As behind a host that handles HTTPS itself: the server takes the address the person used from what that host passes on.
        await using var server = NewServer().WithWebHostBuilder(host => host.UseSetting("ForwardedHeaders_Enabled", "true"));
        server.UseKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        server.StartServer();
        using var http = server.CreateClient();
        Assert.True(http.BaseAddress!.IsLoopback, $"The server listens on {http.BaseAddress}.");
        http.DefaultRequestHeaders.Host = "localhost";
        http.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        var device = new Device(http, token);

        var pulled = await device.Send(HttpMethod.Get, "/sync/pull?since=0");
        var pushed = await device.TryPush(device.NewSection("Work"));
        var refused = await device.Send(HttpMethod.Post, "/sync/push", "{}");
        using var unknown = new HttpRequestMessage(HttpMethod.Get, "/sync/pull?since=0");
        unknown.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-token");
        var unauthorized = await http.SendAsync(unknown, Cancel);

        Assert.Equal(
            (HttpStatusCode.OK, HttpStatusCode.NoContent, HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized),
            (pulled.StatusCode, pushed.StatusCode, refused.StatusCode, unauthorized.StatusCode));
        Assert.All(new[] { pulled, pushed, refused, unauthorized }, reply =>
        {
            var sent = Assert.NotNull(reply.Headers.Date);
            // In whole seconds, of this computer's clock, which is the server's here.
            Assert.InRange(sent, DateTimeOffset.UtcNow.AddSeconds(-30), DateTimeOffset.UtcNow.AddSeconds(1));
            Assert.Equal(0, sent.Millisecond);
        });
    }
}
