using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Roma.Server.Tests;

/// <summary>
/// A new, migrated database for each test, dropped afterwards, on the Postgres server that
/// ROMA_TEST_POSTGRES names. Without that variable the tests are skipped, except in CI, where they fail.
/// </summary>
public abstract class PostgresDatabase : IAsyncLifetime
{
    private const string Variable = "ROMA_TEST_POSTGRES";

    private WebApplicationFactory<Program>? _server;

    protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.SkipWhen(Environment.GetEnvironmentVariable("CI") is null, $"Set {Variable} to a Postgres connection string to run this test.");
            Assert.Fail($"{Variable} is not set.");
        }

        var database = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Database = $"roma_test_{Guid.NewGuid():N}",
            Pooling = false,
        };
        _server = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:Roma", database.ToString()));
        await Use(context => context.Database.MigrateAsync(Cancel));
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_server is not null)
        {
            await Use(context => context.Database.EnsureDeletedAsync(CancellationToken.None));
            await _server.DisposeAsync();
        }
    }

    /// <summary>Runs with a new context made by the server itself, so nothing is read back from memory.</summary>
    protected async Task Use(Func<ServerDbContext, Task> action)
    {
        await using var scope = _server!.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<ServerDbContext>());
    }
}
