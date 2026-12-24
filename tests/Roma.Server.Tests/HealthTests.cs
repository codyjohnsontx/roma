using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Roma.Server.Tests;

public class HealthTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static WebApplicationFactory<Program> Server(string? connectionString) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:Roma", connectionString));

    [Theory]
    [InlineData(null)]
    [InlineData("Host=127.0.0.1;Port=1;Database=nothing-listens-here")]
    public async Task Health_answers_with_no_working_database_and_says_it_did_not_check_one(string? connectionString)
    {
        await using var server = Server(connectionString);

        var reply = await server.CreateClient().GetAsync("/health", Cancel);

        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        Assert.Equal(
            """{"status":"ok","checks":"The server process is running and answers web requests.","doesNotCheck":"The database: whether one is set, can be reached or has its tables."}""",
            await reply.Content.ReadAsStringAsync(Cancel));
    }

    [Fact]
    public async Task Nothing_else_is_reachable()
    {
        await using var server = Server(null);
        var client = server.CreateClient();

        foreach (var path in new[] { "/", "/sync/pull?since=0", "/connect/authorize", "/swagger", "/openapi/v1.json" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path, Cancel)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/sync/push", null, Cancel)).StatusCode);
        var endpoint = Assert.Single(server.Services.GetRequiredService<EndpointDataSource>().Endpoints);
        Assert.Equal("/health", Assert.IsType<RouteEndpoint>(endpoint).RoutePattern.RawText);
    }

    [Fact]
    public void The_server_does_not_ship_SQLite()
    {
        var packages = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Roma.Server.Tests.deps.json"));

        Assert.Contains("Npgsql", packages);
        Assert.DoesNotContain("sqlite", packages, StringComparison.OrdinalIgnoreCase);
    }
}
