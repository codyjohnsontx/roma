using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Storage.Tests;

/// <summary>The queue of rows to send and the merge of rows that come in. Two databases play two computers, and there is no server.</summary>
public sealed class LocalSyncStoreTests : TempDatabase
{
    private const string Ana = "1";
    private const string Ben = "2";

    private ChecklistStore Load() => ChecklistStore.Load(Open());

    private static IEnumerable<string> Waiting(LocalSyncStore sync) => sync.NextPush()?.Rows.Select(r => r.Table.Name) ?? [];

    private static PullReply Page(long version, params SyncRow[] rows) => new([.. rows.Select(r => RowMessage.From(r) with { ServerVersion = version })], version, HasMore: false);

    private static SyncRow Section(string name, DateTime changedAt, Guid? id = null, bool isDeleted = false, int sortOrder = 0)
    {
        var section = new Section { Id = id ?? Guid.NewGuid(), Name = name, SortOrder = sortOrder };
        var device = Guid.NewGuid();
        string[] fields = isDeleted ? ["Name", "SortOrder", "IsDeleted"] : ["Name", "SortOrder"];
        return SyncRow.From(section, section.Id, isDeleted, fields.ToDictionary(f => f, _ => changedAt), fields.ToDictionary(f => f, _ => device));
    }

    [Fact]
    public void A_change_and_its_place_in_the_queue_are_saved_together()
    {
        var store = Load();
        store.Checklist.AddSection("Work");
        Assert.Empty(Waiting(store.Sync));

        store.Save();

        Assert.Equal(["Section"], Waiting(Load().Sync));
    }

    [Fact]
    public void A_change_that_cannot_be_saved_is_not_queued_either()
    {
        var store = Load();
        store.Checklist.AddSection("Work");
        store.Save();
        store.Sync.Claim(Ana, null);
        store.Sync.MarkSent(Ana, store.Sync.NextPush()!.Rows);
        Sql("CREATE TRIGGER Refuse BEFORE INSERT ON OneOffItem BEGIN SELECT RAISE(ABORT, 'refused by the test'); END");
        store.Checklist.RenameSection(store.Checklist.Sections[0].Id, "Office");
        store.Checklist.AddOneOffItem(store.Checklist.Today, store.Checklist.Sections[0].Id, "Call");

        Assert.ThrowsAny<Exception>(() => store.Save());

        Assert.Empty(Waiting(store.Sync));
        Assert.Equal("Work", Sql("SELECT Name FROM Section"));
    }

    [Fact]
    public void A_row_that_changes_while_it_is_on_its_way_stays_in_the_queue()
    {
        var store = Load();
        store.Sync.Claim(Ana, null);
        var work = store.Checklist.AddSection("Work");
        store.Checklist.AddSection("Home");
        store.Save();
        var batch = store.Sync.NextPush()!;
        // The clock has not moved, and still the second change is later than the first.
        store.Checklist.RenameSection(work.Id, "Office");
        store.Save();

        store.Sync.MarkSent(Ana, batch.Rows);

        var row = Assert.Single(store.Sync.NextPush()!.Request.Rows);
        Assert.Equal("Office", row.Fields["Name"].Value.GetString());
    }

    [Fact]
    public void The_oldest_change_goes_first_in_pushes_of_the_given_size()
    {
        var store = Load();
        store.Sync.Claim(Ana, null);
        var names = Enumerable.Range(0, 5).Select(i => $"Section {i}").ToList();
        foreach (var name in names)
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
            store.Checklist.AddSection(name);
            store.Save();
        }

        List<string> sent = [];
        while (store.Sync.NextPush(maxRows: 2) is { } batch)
        {
            Assert.InRange(batch.Rows.Count, 1, 2);
            sent.AddRange(batch.Request.Rows.Select(r => r.Fields["Name"].Value.GetString()!));
            store.Sync.MarkSent(Ana, batch.Rows);
        }

        Assert.Equal(names, sent);
        store.Sync.StartOver(Ana, null);
        Assert.Single(store.Sync.NextPush(maxBytes: 1)!.Rows);
    }

    [Fact]
    public void A_running_timer_goes_after_the_one_it_replaced()
    {
        var store = Load();
        var work = store.Checklist.AddSection("Work");
        var call = store.Checklist.AddOneOffItem(store.Checklist.Today, work.Id, "Call");
        store.Save();
        var engine = new TimerEngine(store.Checklist, store.DeviceId, store.LoadTimer());
        store.Save(engine.Start(ItemKind.OneOff, call.Id, TimerSetup.Countdown(25)));
        Clock.Advance(TimeSpan.FromMinutes(1));
        store.Save(engine.Start(ItemKind.OneOff, call.Id, TimerSetup.Countdown(5)));

        var timers = store.Sync.NextPush()!.Rows.Where(r => r.Table.Name == nameof(TimerRun)).Select(r => ((TimerRun)r.ToRow()).State);

        Assert.Equal([TimerRunState.Stopped, TimerRunState.Running], timers);
    }

    [Fact]
    public void A_refused_row_waits_for_a_change_or_a_retry()
    {
        var store = Load();
        store.Sync.Claim(Ana, null);
        var work = store.Checklist.AddSection("Work");
        store.Save();
        store.Sync.MarkRefused(Ana, store.Sync.NextPush()!.Rows[0]);
        Assert.True(store.Sync.HasRefused());
        Assert.Null(store.Sync.NextPush());

        store.Sync.RetryRefused();
        Assert.NotNull(store.Sync.NextPush());
        store.Sync.MarkRefused(Ana, store.Sync.NextPush()!.Rows[0]);
        store.Checklist.RenameSection(work.Id, "Office");
        store.Save();

        Assert.Equal((true, false), (store.Sync.NextPush() is not null, store.Sync.HasRefused()));
    }

    [Fact]
    public void A_list_belongs_to_the_first_account_and_late_answers_for_another_one_do_nothing()
    {
        var sync = Load().Sync;
        Assert.Null(sync.GetAccount());
        Assert.True(sync.Claim(Ana, "ana@example.com"));
        Assert.True(sync.Claim(Ana, null));
        Assert.False(sync.Claim(Ben, "ben@example.com"));
        Assert.Equal(new SyncAccount(Ana, "ana@example.com", 0, null), Load().Sync.GetAccount());

        Assert.Equal(PullResult.Outdated, sync.ApplyPull(Ben, 0, Page(7, Section("Garden", UtcNow))));
        sync.SetSynced(Ben);

        Assert.Equal(0L, Sql("SELECT count(*) FROM Section"));
        Assert.Equal((0, null), (sync.GetAccount()!.Since, sync.GetAccount()!.LastSyncedAtUtc));
    }

    [Fact]
    public void A_pulled_page_is_stored_once_and_is_not_sent_back()
    {
        var sync = Load().Sync;
        sync.Claim(Ana, null);
        var page = Page(7, Section("Work", UtcNow), Section("Gone", UtcNow, isDeleted: true));

        Assert.Equal(PullResult.Changed, sync.ApplyPull(Ana, 0, page));
        Assert.Equal(PullResult.Outdated, sync.ApplyPull(Ana, 0, page));
        Assert.Equal(PullResult.NothingNew, sync.ApplyPull(Ana, 7, page));

        Assert.Null(sync.NextPush());
        Assert.Equal(7, sync.GetAccount()!.Since);
        Assert.Equal("Work", Assert.Single(Load().Checklist.Sections).Name);
        Assert.Equal(7L, Sql("SELECT ServerVersion FROM Section WHERE Name = 'Work'"));
    }

    [Fact]
    public void A_pulled_row_joins_a_local_change_field_by_field_and_the_local_one_still_waits()
    {
        var store = Load();
        store.Sync.Claim(Ana, null);
        var work = store.Checklist.AddSection("Work");
        store.Save();
        Clock.Advance(TimeSpan.FromMinutes(1));
        store.Checklist.RenameSection(work.Id, "Office");
        store.Save();
        // Between the two changes here, another computer changed both fields.
        var pulled = Section("Job", UtcNow.AddSeconds(-30), work.Id, sortOrder: 5);

        store.Sync.ApplyPull(Ana, 0, Page(3, pulled));

        var row = Assert.Single(store.Sync.NextPush()!.Rows);
        Assert.Equal(new Section { Id = work.Id, Name = "Office", SortOrder = 5 }, row.ToRow());
        Assert.Equal((store.DeviceId, pulled.DeviceId), (row.Fields["Name"].DeviceId, row.Fields["SortOrder"].DeviceId));
    }

    [Fact]
    public void A_page_with_something_unknown_stores_nothing()
    {
        var sync = Load().Sync;
        sync.Claim(Ana, null);
        var good = Page(7, Section("Work", UtcNow));
        var page = good with { Rows = [.. good.Rows, good.Rows[0] with { Id = Guid.NewGuid(), Table = "Goal" }] };

        Assert.Throws<SyncException>(() => sync.ApplyPull(Ana, 0, page));

        Assert.Equal(0L, Sql("SELECT count(*) FROM Section"));
        Assert.Equal(0, sync.GetAccount()!.Since);
    }

    [Fact]
    public void Starting_over_sends_every_row_but_the_timers_and_time_of_other_devices()
    {
        var store = Load();
        store.Sync.Claim(Ana, null);
        store.Checklist.AddSection("Work");
        store.Save();
        store.Sync.MarkSent(Ana, store.Sync.NextPush()!.Rows);
        var entry = new TimeEntry
        {
            Id = Guid.NewGuid(), ItemId = Guid.NewGuid(), ItemKind = ItemKind.OneOff, Day = new(2026, 12, 22),
            StartedAtUtc = UtcNow, EndedAtUtc = UtcNow.AddMinutes(1), Seconds = 60, DeviceId = Guid.NewGuid(), Finished = false,
        };
        var fields = SyncTable.All[nameof(TimeEntry)].Fields.Keys.ToDictionary(f => f, _ => UtcNow);
        store.Sync.ApplyPull(Ana, 0, Page(9,
            Section("Home", UtcNow),
            SyncRow.From(entry, entry.Id, false, fields, fields.ToDictionary(f => f.Key, _ => entry.DeviceId))));
        Assert.Null(store.Sync.NextPush());

        store.Sync.StartOver(Ben, "ben@example.com");

        Assert.Equal(["Section", "Section"], Waiting(store.Sync));
        Assert.Equal((Ben, 0), (store.Sync.GetAccount()!.Id, store.Sync.GetAccount()!.Since));
    }

    [Fact]
    public void The_time_of_the_last_sync_stays_with_its_account()
    {
        var sync = Load().Sync;
        sync.Claim(Ana, null);
        sync.SetSynced(Ana);

        sync.StartOver(Ana, null);
        Assert.Equal(UtcNow, sync.GetAccount()!.LastSyncedAtUtc);

        sync.StartOver(Ben, null);
        Assert.Null(sync.GetAccount()!.LastSyncedAtUtc);
    }

    [Fact]
    public void Changes_from_a_clock_that_was_ahead_get_the_time_it_is_now()
    {
        var store = Load();
        store.Sync.Claim(Ana, null);
        store.Checklist.AddSection("Work");
        store.Save();
        Clock.Advance(TimeSpan.FromHours(2));
        store.Checklist.AddSection("Home");
        store.Save();
        Assert.False(store.Sync.RestampFromFuture());

        Clock.Advance(TimeSpan.FromHours(-1));
        Assert.True(store.Sync.RestampFromFuture());

        var times = store.Sync.NextPush()!.Rows.SelectMany(r => r.Fields.Values).Select(f => f.ChangedAtUtc).Distinct();
        Assert.Equal([UtcNow.AddHours(-1), UtcNow], times);
        Assert.False(store.Sync.RestampFromFuture());
    }

    [Fact]
    public void A_database_from_before_sync_sends_everything_it_has_as_changed_here()
    {
        var store = Load();
        var call = store.Checklist.AddOneOffItem(store.Checklist.Today, store.Checklist.AddSection("Work").Id, "Call");
        store.Save();
        store.Checklist.DeleteOneOffItem(store.Checklist.Today, call.Id);
        store.Save();
        using (var context = Open().CreateContext())
        {
            context.GetService<IMigrator>().Migrate("20261224094728_CollapsedSections");
        }

        Assert.Equal(0L, Sql("SELECT count(*) FROM pragma_table_info('Section') WHERE name IN ('SendState', 'FieldDevices')"));

        var after = Load();

        var rows = after.Sync.NextPush()!.Rows.ToDictionary(r => r.Table.Name);
        Assert.Equal(["OneOffItem", "Section"], rows.Keys.Order());
        Assert.Equal(["Name", "SortOrder"], rows["Section"].Fields.Keys.Order());
        Assert.True(rows["OneOffItem"].IsDeleted);
        Assert.All(rows.Values.SelectMany(r => r.Fields.Values), f => Assert.Equal(after.DeviceId, f.DeviceId));
        Assert.Null(after.Sync.GetAccount());
    }
}
