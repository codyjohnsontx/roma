using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Roma.Server.Tests;

/// <summary>
/// A new database for each test, migrated unless Prepare is overridden, dropped afterwards, on the Postgres server that
/// ROMA_TEST_POSTGRES names. Without that variable the tests are skipped, except in CI, where they fail.
/// </summary>
public abstract class PostgresDatabase : IAsyncLifetime
{
    private const string Variable = "ROMA_TEST_POSTGRES";

    private WebApplicationFactory<Program>? _server;
    private string _database = "";

    protected FakeGoogle Google { get; } = new();

    protected WebApplicationFactory<Program> Server => _server!;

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
        _database = database.ToString();
        _server = NewServer();
        await Prepare();
    }

    /// <summary>Makes the database before each test, with its tables unless overridden.</summary>
    protected virtual Task Prepare() => Use(context => context.Database.MigrateAsync(Cancel));

    public virtual async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_server is not null)
        {
            await Use(context => context.Database.EnsureDeletedAsync(CancellationToken.None));
            await _server.DisposeAsync();
        }
    }

    /// <summary>Another server on the same database with the same settings, as after a restart.</summary>
    protected WebApplicationFactory<Program> NewServer(params (string Name, string? Value)[] changes) => TestServer.Create(_database, Google, changes);

    /// <summary>A connection of its own, to hold locks that a request has to wait for.</summary>
    protected async Task<NpgsqlConnection> Connect()
    {
        var connection = new NpgsqlConnection(_database);
        await connection.OpenAsync(Cancel);
        return connection;
    }

    /// <summary>Runs with a new context made by the server itself, so nothing is read back from memory.</summary>
    protected async Task Use(Func<ServerDbContext, Task> action)
    {
        await using var scope = Server.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<ServerDbContext>());
    }
}
