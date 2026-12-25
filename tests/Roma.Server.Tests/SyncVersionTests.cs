using System.Net;
using Npgsql;
using Roma.Core.Days;
using Roma.Core.Sync;
using Xunit;

namespace Roma.Server.Tests;

/// <summary>Server versions: pages, and pushes and pulls that overlap.</summary>
public class SyncVersionTests : SyncTest
{
    [Fact]
    public async Task A_push_has_a_largest_size_and_a_pull_comes_in_pages()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        await IsRefused(HttpStatusCode.RequestEntityTooLarge, SyncErrors.TooLarge, await laptop.Send(
            HttpMethod.Post, "/sync/push", new string(' ', PushRequest.MaxBytes + 1)));

        // Mixed tables, so that a page has to be put together from several.
        var rows = Enumerable.Range(0, PushRequest.MaxRows + 1).Select(i => i % 2 == 0 ? laptop.NewSection($"{i}") : laptop.NewItem($"{i}")).ToArray();
        await IsRefused(HttpStatusCode.RequestEntityTooLarge, SyncErrors.TooLarge, await laptop.TryPush(rows));
        Assert.Empty(await laptop.Pull());

        await laptop.Push(rows[..^1]);
        await laptop.Push(rows[^1]);
        var pulled = await desktop.Pull();

        Assert.Equal(Enumerable.Range(1, rows.Length).Select(v => (long?)v), pulled.Select(r => r.ServerVersion));
        SameRows(laptop, desktop);
    }

    [Fact]
    public async Task Rows_with_long_texts_come_in_shorter_pages_and_none_is_skipped()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        for (var i = 0; i < 8; i++)
        {
            // The sections are short, so they are all found while the items before them still wait for a later page.
            await laptop.Push(laptop.NewItem(new string('a', 900_000)), laptop.NewSection($"{i}"));
        }

        // Pull checks the size of each page.
        var pulled = await desktop.Pull();

        Assert.Equal(Enumerable.Range(1, 16).Select(v => (long?)v), pulled.Select(r => r.ServerVersion));
        SameRows(laptop, desktop);
    }

    [Theory]
    [InlineData("", HttpStatusCode.BadRequest, SyncErrors.Malformed)]
    [InlineData("?since=", HttpStatusCode.BadRequest, SyncErrors.Malformed)]
    [InlineData("?since=-1", HttpStatusCode.BadRequest, SyncErrors.Malformed)]
    [InlineData("?since=now", HttpStatusCode.BadRequest, SyncErrors.Malformed)]
    [InlineData("?since=1", HttpStatusCode.Conflict, SyncErrors.UnknownVersion)]
    public async Task A_pull_needs_a_version_the_account_has_had(string query, HttpStatusCode status, string error) =>
        await IsRefused(status, error, await (await SignIn()).Send(HttpMethod.Get, "/sync/pull" + query));

    [Fact]
    public async Task A_pull_never_skips_the_rows_of_a_push_that_is_still_being_stored()
    {
        var (laptop, desktop, reader) = (await SignIn(), await SignIn(), await SignIn());
        await using var blocker = await Connect();
        await using var transaction = await blocker.BeginTransactionAsync(Cancel);
        await Run(blocker, """LOCK TABLE "TimeEntry" IN SHARE MODE""");

        // The first push has its versions and waits to insert its time entry. The second one starts after that.
        var first = laptop.Push(laptop.NewSection("First"), laptop.NewEntry());
        await Waiting(1);
        var second = desktop.Push(desktop.NewSection("Second"));
        await Waiting(2);

        // Neither can be seen yet, and the pull does not wait for them.
        Assert.Empty(await reader.Pull());
        Assert.Equal(0, reader.Since);
        Assert.False(first.IsCompleted || second.IsCompleted);

        await transaction.CommitAsync(Cancel);
        await Task.WhenAll(first, second);
        var rows = await reader.Pull();
        Assert.Equal([1, 2, 3], rows.Select(r => r.ServerVersion!.Value));
        Assert.Equal("Second", reader.Row<Section>(rows[2].Id).Name);
    }

    [Fact]
    public async Task A_timer_that_ends_while_a_push_waits_does_not_count_as_running()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        var endsAt = DateTime.UtcNow.AddSeconds(4);
        await laptop.Push(laptop.NewTimer(endsAt: endsAt));
        await using var blocker = await Connect();
        await using var transaction = await blocker.BeginTransactionAsync(Cancel);
        await Run(blocker, "SELECT 1 FROM \"User\" FOR UPDATE");

        var push = desktop.Push(desktop.NewTimer());
        await Waiting(1);
        while (DateTime.UtcNow <= endsAt)
        {
            await Task.Delay(50, Cancel);
        }

        await transaction.CommitAsync(Cancel);
        await push;
    }

    [Fact]
    public async Task A_pull_reads_every_table_at_one_moment()
    {
        var (laptop, reader) = (await SignIn(), await SignIn());
        await using var blocker = await Connect();
        await using var transaction = await blocker.BeginTransactionAsync(Cancel);
        await Run(blocker, """LOCK TABLE "RoutineItem" IN ACCESS EXCLUSIVE MODE""");

        // The pull has read the sections and waits for the next table while a section and a time entry are stored.
        var pull = reader.Pull();
        await Waiting(1);
        await laptop.Push(laptop.NewSection("Work"), laptop.NewEntry());
        await transaction.CommitAsync(Cancel);

        Assert.Empty(await pull);
        Assert.Equal(2, (await reader.Pull()).Count);
    }

    [Fact]
    public async Task A_device_that_pulls_while_others_push_ends_with_every_row()
    {
        var writers = new[] { await SignIn(), await SignIn(), await SignIn(), await SignIn() };
        var reader = await SignIn();

        var pushes = Task.WhenAll(writers.Select(async writer =>
        {
            for (var i = 0; i < 15; i++)
            {
                await writer.Push(writer.NewSection($"{i}"), writer.NewEntry(), writer.NewItem($"{i}"));
            }
        }));
        while (!pushes.IsCompleted)
        {
            await reader.Pull();
        }

        await pushes;
        await reader.Pull();
        Assert.Equal(writers.SelectMany(w => w.Rows.Keys).Order(), reader.Rows.Keys.Order());
    }

    private static async Task Run(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    /// <summary>Waits until this many requests wait for a lock in this test's database.</summary>
    private async Task Waiting(long count)
    {
        // Not the connection with the open transaction, which would see the same activity each time.
        await using var connection = await Connect();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'", connection);
        while ((long)(await command.ExecuteScalarAsync(limit.Token))! < count)
        {
            await Task.Delay(20, limit.Token);
        }
    }
}
