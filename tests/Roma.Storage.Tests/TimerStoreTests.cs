using Microsoft.Data.Sqlite;
using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Storage.Tests;

/// <summary>A timer engine over the stored checklist: saving what it did, and finding the timer again after a restart.</summary>
public class TimerStoreTests : TempDatabase
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);

    [Fact]
    public void A_timer_is_saved_with_what_it_changed_on_the_list_and_found_again_after_a_restart()
    {
        var (store, engine, guitar) = StoreWithItem();

        store.Save(engine.Start(ItemKind.Routine, guitar, TimerSetup.Countdown(30), rememberSetup: true));
        Clock.Advance(TimeSpan.FromMinutes(12));

        var restarted = ChecklistStore.Load(Open());
        var stored = restarted.LoadTimer();
        Assert.Equal(TimerRunState.Running, stored!.State);
        Assert.Equal(TimerSetup.Countdown(30), restarted.Checklist.RoutineItems.Single().TimerSetup);
        var resumed = new TimerEngine(restarted.Checklist, restarted.DeviceId, stored);
        Assert.Equal(TimeSpan.FromMinutes(18), resumed.TimeLeft);

        Clock.Advance(TimeSpan.FromMinutes(18));
        restarted.Save(resumed.Tick());

        var finished = ChecklistStore.Load(Open());
        Assert.Null(finished.LoadTimer());
        Assert.True(finished.Checklist.GetToday().Sections.Single().Items.Single().IsDone);
        using var context = Open().CreateContext();
        Assert.Equal(1800, context.TimeEntries.Single().Seconds);
        Assert.Equal(TimerRunState.Finished, context.TimerRuns.Single().State);
    }

    [Fact]
    public void Only_a_running_or_paused_timer_is_found()
    {
        var (store, engine, guitar) = StoreWithItem();
        Assert.Null(store.LoadTimer());

        store.Save(engine.Start(ItemKind.Routine, guitar, TimerSetup.Countdown(30)));
        Clock.Advance(TimeSpan.FromMinutes(5));
        store.Save(engine.Pause());
        Assert.Equal(TimerRunState.Paused, store.LoadTimer()!.State);

        store.Save(engine.Stop());
        Assert.Null(store.LoadTimer());

        // The newest one, when a second timer was started after the first was stopped.
        Clock.Advance(TimeSpan.FromMinutes(5));
        store.Save(engine.Start(ItemKind.Routine, guitar, TimerSetup.Countdown(15)));
        Assert.Equal(TimerSetup.Countdown(15), store.LoadTimer()!.Setup);
    }

    [Fact]
    public void Saving_a_timer_also_saves_list_changes_that_were_waiting()
    {
        var (store, engine, guitar) = StoreWithItem();
        store.Checklist.RenameSection(store.Checklist.Sections.Single().Id, "Evening");

        store.Save(engine.Start(ItemKind.Routine, guitar, TimerSetup.Countdown(30)));

        Assert.Equal("Evening", ChecklistStore.Load(Open()).Checklist.Sections.Single().Name);
    }

    [Fact]
    public void Remembering_a_setup_writes_only_that_field_so_another_copys_check_is_kept()
    {
        var first = ChecklistStore.Load(Open());
        var call = first.Checklist.AddOneOffItem(Dec22, first.Checklist.AddSection("Home").Id, "Call the bank").Id;
        first.Save();
        var second = ChecklistStore.Load(Open());
        second.Checklist.SetDone(Dec22, ItemKind.OneOff, call, true);
        second.Save();

        var engine = new TimerEngine(first.Checklist, first.DeviceId);
        first.Save(engine.Start(ItemKind.OneOff, call, TimerSetup.Countdown(20), rememberSetup: true));

        var item = ChecklistStore.Load(Open()).Checklist.OneOffItems.Single();
        Assert.Equal(TimerSetup.Countdown(20), item.TimerSetup);
        Assert.Equal(Dec22, item.DoneOn);
    }

    [Fact]
    public void A_timer_save_that_fails_writes_nothing_and_reloading_gives_what_is_saved()
    {
        var (store, engine, guitar) = StoreWithItem();
        store.Save(engine.Start(ItemKind.Routine, guitar, TimerSetup.Countdown(30)));
        Clock.Advance(TimeSpan.FromMinutes(30));
        Sql("ALTER TABLE TimeEntry RENAME TO Lost");

        // The finish logs time, checks the item and ends the timer. None of it may be saved without the rest.
        Assert.Throws<SqliteException>(() => store.Save(engine.Tick()));

        Sql("ALTER TABLE Lost RENAME TO TimeEntry");
        var reloaded = store.Reload();
        Assert.False(reloaded.Checklist.GetToday().Sections.Single().Items.Single().IsDone);
        Assert.Equal(TimerRunState.Running, reloaded.LoadTimer()!.State);

        // A new engine from what is saved works the finish out again.
        reloaded.Save(new TimerEngine(reloaded.Checklist, reloaded.DeviceId, reloaded.LoadTimer()).Tick());
        var saved = ChecklistStore.Load(Open());
        Assert.True(saved.Checklist.GetToday().Sections.Single().Items.Single().IsDone);
        Assert.Null(saved.LoadTimer());
    }

    [Fact]
    public void Logged_time_counts_in_the_stores_checklist_at_once_and_reads_the_same_after_a_reload()
    {
        var (store, engine, guitar) = StoreWithItem();
        store.Save(engine.Start(ItemKind.Routine, guitar, TimerSetup.Countdown(30)));
        Clock.Advance(TimeSpan.FromMinutes(10));

        store.Save(engine.Stop());

        // The checklist that was saved already counts the time, and a fresh load counts it once.
        var item = store.Checklist.GetToday().Sections.Single().Items.Single();
        Assert.Equal((600, new RoutineStreak(0, 600)), (item.LoggedSeconds, item.Streak));
        var saved = ChecklistStore.Load(Open()).Checklist;
        Assert.Equal(store.Checklist.TimeEntries.Single().Id, saved.TimeEntries.Single().Id);
        Assert.Equal(item, saved.GetToday().Sections.Single().Items.Single());
    }

    [Fact]
    public void A_timer_that_cannot_be_read_is_reported_with_the_database_path()
    {
        var (store, _, _) = StoreWithItem();
        Sql("ALTER TABLE TimerRun RENAME TO Lost");

        var error = Assert.Throws<RomaDatabaseException>(() => store.LoadTimer());

        Assert.Contains(DbPath, error.Message);
    }

    [Fact]
    public void The_timers_of_other_computers_are_found_apart_from_this_ones()
    {
        var (store, engine, guitar) = StoreWithItem();
        var none = store.LoadOtherTimers();
        Assert.Null(none.AccountId);
        Assert.Empty(none.Runs);
        store.Save(engine.Start(ItemKind.Routine, guitar, TimerSetup.Countdown(30)));
        var running = Elsewhere(TimerRunState.Running);
        var paused = Elsewhere(TimerRunState.Paused);
        store.Sync.Claim("1", null);

        store.Sync.ApplyPull("1", 0, new([.. new[] { running, paused, Elsewhere(TimerRunState.Stopped), Elsewhere(TimerRunState.Finished) }.Select(Pulled)], 4, HasMore: false));

        Assert.Equal("1", store.LoadOtherTimers().AccountId);
        Assert.Equal([running, paused], store.LoadOtherTimers().Runs.OrderBy(r => r.State));
        // This computer still goes on with its own timer only.
        Assert.Equal(store.DeviceId, store.LoadTimer()!.DeviceId);
        Assert.Equal(guitar, store.LoadTimer()!.ItemId);
    }

    [Fact]
    public void Another_account_gets_the_list_without_the_unfinished_timers_of_other_computers()
    {
        var (store, engine, guitar) = StoreWithItem();
        store.Save(engine.Start(ItemKind.Routine, guitar, TimerSetup.Countdown(30)));
        Clock.Advance(TimeSpan.FromMinutes(5));
        store.Save(engine.Stop());
        store.Save(engine.Start(ItemKind.Routine, guitar, TimerSetup.Countdown(15)));
        var own = store.LoadTimer();
        var stopped = Elsewhere(TimerRunState.Stopped);
        store.Sync.Claim("1", null);
        store.Sync.ApplyPull("1", 0, new([.. new[] { Elsewhere(TimerRunState.Running), Elsewhere(TimerRunState.Paused), stopped }.Select(Pulled)], 3, HasMore: false));

        store.Sync.HandOver("1", null);
        Assert.Equal(2, store.LoadOtherTimers().Runs.Count);

        store.Sync.HandOver("2", null);
        Assert.Equal("2", store.LoadOtherTimers().AccountId);
        Assert.Empty(store.LoadOtherTimers().Runs);
        Assert.Equal(own, store.LoadTimer());
        using var context = Open().CreateContext();
        Assert.Equal(stopped.Id, Assert.Single(context.TimerRuns.AsEnumerable(), r => r.DeviceId != store.DeviceId).Id);
        Assert.Equal(300, Assert.Single(context.TimeEntries.AsEnumerable()).Seconds);
    }

    [Fact]
    public void Other_computers_timers_that_cannot_be_read_say_which_file()
    {
        var (store, _, _) = StoreWithItem();
        Sql("ALTER TABLE TimerRun RENAME TO Lost");

        var error = Assert.Throws<RomaDatabaseException>(() => store.LoadOtherTimers());

        Assert.Contains(DbPath, error.Message);
    }

    private TimerRun Elsewhere(TimerRunState state) => new()
    {
        Id = Guid.NewGuid(),
        // Its item is not on this computer.
        ItemId = Guid.NewGuid(),
        ItemKind = ItemKind.OneOff,
        DeviceId = Guid.NewGuid(),
        Setup = TimerSetup.FocusRounds(25, 5),
        StartedAtUtc = UtcNow,
        PhaseIndex = 0,
        PhaseEndsAtUtc = UtcNow.AddMinutes(25),
        PausedAtUtc = state == TimerRunState.Paused ? UtcNow.AddMinutes(5) : null,
        State = state,
    };

    private RowMessage Pulled(TimerRun run, int index)
    {
        var fields = SyncTable.All[nameof(TimerRun)].Fields.Keys
            .Where(f => f != SyncTable.IsDeleted && (f != nameof(TimerRun.PausedAtUtc) || run.PausedAtUtc is not null))
            .ToDictionary(f => f, _ => UtcNow);
        return RowMessage.From(SyncRow.From(run, run.Id, false, fields, fields.ToDictionary(f => f.Key, _ => run.DeviceId))) with { ServerVersion = index + 1 };
    }

    private (ChecklistStore Store, TimerEngine Engine, Guid Guitar) StoreWithItem()
    {
        var store = ChecklistStore.Load(Open());
        var guitar = store.Checklist.AddRoutineItem(Dec22, store.Checklist.AddSection("Home").Id, "Guitar").Id;
        store.Save();
        return (store, new TimerEngine(store.Checklist, store.DeviceId), guitar);
    }
}
