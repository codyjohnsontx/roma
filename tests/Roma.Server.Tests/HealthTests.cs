using System.Net;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Roma.Server.Tests;

public class HealthTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Health_answers_while_the_database_is_down()
    {
        await using var server = TestServer.Create(TestServer.NoDatabase);

        var reply = await server.CreateClient().GetAsync("/health", Cancel);

        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        Assert.Equal("""{"status":"ok"}""", await reply.Content.ReadAsStringAsync(Cancel));
    }

    [Fact]
    public async Task Only_health_sign_in_and_sync_are_reachable()
    {
        await using var server = TestServer.Create(TestServer.NoDatabase);
        var client = server.CreateClient();

        foreach (var path in new[] { "/", "/sync", "/swagger", "/openapi/v1.json" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path, Cancel)).StatusCode);
        }

        // Without a token the database is not even asked.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/sync/pull?since=0", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/sync/push", null, Cancel)).StatusCode);
        Assert.Equal(
            ["/connect/authorize", "/connect/token", "/health", "/sync/pull", "/sync/push"],
            server.Services.GetRequiredService<EndpointDataSource>().Endpoints
                .Select(endpoint => Assert.IsType<RouteEndpoint>(endpoint).RoutePattern.RawText!).Order());
    }
}
