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
    public async Task Only_health_and_sign_in_are_reachable()
    {
        await using var server = TestServer.Create(TestServer.NoDatabase);
        var client = server.CreateClient();

        foreach (var path in new[] { "/", "/sync/pull?since=0", "/swagger", "/openapi/v1.json" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path, Cancel)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/sync/push", null, Cancel)).StatusCode);
        Assert.Equal(
            ["/connect/authorize", "/connect/token", "/health"],
            server.Services.GetRequiredService<EndpointDataSource>().Endpoints
                .Select(endpoint => Assert.IsType<RouteEndpoint>(endpoint).RoutePattern.RawText!).Order());
    }
}
