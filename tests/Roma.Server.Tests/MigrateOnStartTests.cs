using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace Roma.Server.Tests;

/// <summary>Starts servers on an existing database without tables, which is what a new hosted database is.</summary>
public class MigrateOnStartTests : PostgresDatabase
{
    protected override Task Prepare() => Use(context => context.GetService<IRelationalDatabaseCreator>().CreateAsync(Cancel));

    private async Task Start(string? migrate)
    {
        await using var server = NewServer((Settings.MigrateOnStart, migrate));
        Assert.Equal(HttpStatusCode.OK, (await server.CreateClient().GetAsync("/health", Cancel)).StatusCode);
    }

    [Fact]
    public async Task Copies_starting_at_once_on_an_empty_database_all_come_up()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => Start("true"), Cancel)));

        await Use(async context =>
        {
            Assert.Empty(await context.Database.GetPendingMigrationsAsync(Cancel));
            Assert.Equal([TestServer.Owner], await context.Set<AllowedUser>().Select(a => a.Email).ToListAsync(Cancel));
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("false")]
    public async Task The_database_is_left_alone_unless_asked(string? migrate)
    {
        await Start(migrate);

        await Use(async context => Assert.Empty(await context.Database.GetAppliedMigrationsAsync(Cancel)));
    }
}

public class MigrateOnStartWithoutDatabaseTests
{
    [Fact]
    public async Task A_database_that_is_down_stops_the_start_with_the_reason()
    {
        await using var server = TestServer.Create(TestServer.NoDatabase, (Settings.MigrateOnStart, "true"));

        var error = Assert.Throws<InvalidOperationException>(() => server.CreateClient());

        Assert.Contains("could not reach or migrate the database", error.Message);
        Assert.IsAssignableFrom<NpgsqlException>(error.InnerException);
    }
}
