using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Storage.Tests;

/// <summary>
/// The days of items that were made while this computer's clock was ahead, once the clock is right again.
/// The clock starts at 9:00 AM on December 22. A day starts at 4:00 AM, so 20 hours on it is 5:00 AM on the 23rd,
/// which is the next day, and 2 hours on it is still the 22nd.
/// </summary>
public sealed class ClockAheadDayTests : TempDatabase
{
    private const string Ana = "1";

    private static readonly DateOnly Today = new(2026, 12, 22);
    private static readonly TimeSpan AcrossFourAm = TimeSpan.FromHours(20);
    private static readonly TimeSpan SameSideOfFourAm = TimeSpan.FromHours(2);

    private readonly ChecklistStore _store;
    private readonly Guid _work;

    public ClockAheadDayTests()
    {
        _store = ChecklistStore.Load(Open());
        _store.Sync.Claim(Ana, null);
        _work = _store.Checklist.AddSection("Work").Id;
        _store.Save();
        _store.Sync.MarkSent(Ana, _store.Sync.NextPush(Ana)!.Rows);
    }

    private Checklist List => _store.Checklist;

    private Checklist Stored => ChecklistStore.Load(Open()).Checklist;

    private OneOffItem AddOneOff(string title = "Call")
    {
        var item = List.AddOneOffItem(List.Today, _work, title);
        _store.Save();
        return item;
    }

    private RoutineItem AddEveryDay(string title = "Stretch")
    {
        var item = List.AddRoutineItem(List.Today, _work, title);
        _store.Save();
        return item;
    }

    /// <summary>Sets the clock right again and does what the app does when the server has refused the changes as ahead.</summary>
    private bool Correct(TimeSpan lead)
    {
        Clock.Advance(-lead);
        return _store.Sync.RestampFromFuture(Ana);
    }

    private IEnumerable<FieldChange> WaitingFields() => _store.Sync.NextPush(Ana)?.Rows.SelectMany(r => r.Fields.Values) ?? [];

    [Fact]
    public void Items_made_while_the_clock_was_ahead_across_4_AM_move_to_today()
    {
        Clock.Advance(AcrossFourAm);
        Assert.Equal(Today.AddDays(1), List.Today);
        AddOneOff();
        AddEveryDay();

        Assert.True(Correct(AcrossFourAm));

        Assert.Equal(Today, Stored.Today);
        Assert.Equal(Today, Assert.Single(Stored.OneOffItems).Day);
        Assert.Equal(Today, Assert.Single(Stored.RoutineItems).StartsOn);
        Assert.Equal(["[ ] Call", "[ ] Stretch"], Shown(Stored.GetToday()));
        // The new days wait to be sent with the time it is now, like the rest of the rows.
        Assert.All(WaitingFields(), f => Assert.Equal(UtcNow, f.ChangedAtUtc));
    }

    [Fact]
    public void Correcting_again_changes_nothing_more()
    {
        Clock.Advance(AcrossFourAm);
        AddOneOff();
        AddEveryDay();
        Assert.True(Correct(AcrossFourAm));
        var rows = Rows();

        Assert.False(_store.Sync.RestampFromFuture(Ana));

        Assert.Equal(rows, Rows());
    }

    [Fact]
    public void A_clock_ahead_on_the_same_side_of_4_AM_changes_no_day()
    {
        Clock.Advance(SameSideOfFourAm);
        Assert.Equal(Today, List.Today);
        var call = AddOneOff();
        List.SetDone(List.Today, ItemKind.OneOff, call.Id, done: true);
        _store.Save();
        var before = Stored.OneOffItems.Single();

        Assert.True(Correct(SameSideOfFourAm));

        Assert.Equal(before, Stored.OneOffItems.Single());
        Assert.Equal((Today, Today), (before.Day, before.DoneOn));
    }

    [Fact]
    public void A_clock_ahead_by_several_days_moves_its_items_to_today_and_no_further_back()
    {
        var lead = TimeSpan.FromDays(3);
        Clock.Advance(lead);
        AddOneOff();
        // The next morning by the wrong clock, which is another day again.
        Clock.Advance(TimeSpan.FromDays(1));
        AddEveryDay();

        Assert.True(Correct(lead));

        // One real day has passed since the first item, and it goes to today all the same.
        Assert.Equal(Today.AddDays(1), Stored.Today);
        Assert.Equal(Stored.Today, Stored.OneOffItems.Single().Day);
        Assert.Equal(Stored.Today, Stored.RoutineItems.Single().StartsOn);
    }

    [Fact]
    public void A_clock_that_is_corrected_only_in_part_moves_the_items_to_the_day_it_shows_and_then_to_today()
    {
        Clock.Advance(TimeSpan.FromDays(3));
        AddOneOff();

        Assert.True(Correct(TimeSpan.FromDays(2)));
        Assert.Equal(Today.AddDays(1), Stored.OneOffItems.Single().Day);

        Assert.True(Correct(TimeSpan.FromDays(1)));
        Assert.Equal(Today, Stored.OneOffItems.Single().Day);
    }

    [Fact]
    public void An_item_dated_later_on_purpose_stays_where_it_is()
    {
        // No screen can date an item later yet. These rows are written the way a later version would write them.
        var planned = AddOneOff("Renew passport");
        var nextWeek = Today.AddDays(7);
        SetDay(nameof(OneOffItem), planned.Id, "Day", nextWeek);
        Clock.Advance(AcrossFourAm);
        // Planned while the clock was wrong: its day is later than the day the wrong clock showed.
        var plannedAhead = AddEveryDay("Water the plants");
        SetDay(nameof(RoutineItem), plannedAhead.Id, "StartsOn", nextWeek);
        AddOneOff("Call");

        Assert.True(Correct(AcrossFourAm));

        Assert.Equal(nextWeek, Stored.OneOffItems.Single(i => i.Id == planned.Id).Day);
        Assert.Equal(nextWeek, Stored.RoutineItems.Single().StartsOn);
        Assert.Equal(Today, Stored.OneOffItems.Single(i => i.Title == "Call").Day);
    }

    [Fact]
    public void A_clock_less_than_5_minutes_ahead_changes_no_day_because_the_server_may_have_the_item()
    {
        // 3:58 AM on the 23rd, which is still the 22nd.
        Clock.Advance(TimeSpan.FromHours(18) + TimeSpan.FromMinutes(58));
        Assert.Equal(Today, List.Today);
        var lead = TimeSpan.FromMinutes(4);
        Clock.Advance(lead);
        Assert.Equal(Today.AddDays(1), List.Today);
        AddOneOff();

        Assert.True(Correct(lead));

        Assert.Equal(Today.AddDays(1), Stored.OneOffItems.Single().Day);
    }

    [Theory]
    // The other computer is in a zone where the next day has begun, and both clocks are right.
    [InlineData(0)]
    // The same, and this computer's clock was set back too far, so the other one's change times are ahead of it.
    [InlineData(20)]
    public void An_item_from_another_computer_stays_on_its_day(int hoursThisClockIsBehind)
    {
        var tomorrow = Today.AddDays(1);
        var theirs = new OneOffItem { Id = Guid.NewGuid(), SectionId = _work, Title = "From Tokyo", SortOrder = 0, Day = tomorrow };
        var (device, changedAt) = (Guid.NewGuid(), UtcNow.AddHours(hoursThisClockIsBehind));
        string[] fields = ["SectionId", "Title", "SortOrder", "Day"];
        var row = SyncRow.From(theirs, theirs.Id, isDeleted: false, fields.ToDictionary(f => f, _ => changedAt), fields.ToDictionary(f => f, _ => device));
        _store.Sync.ApplyPull(Ana, 0, new PullReply([RowMessage.From(row, 1)], 1, HasMore: false));
        // It is changed here while this clock is ahead, so it waits with a change time in the future.
        Clock.Advance(AcrossFourAm);
        var store = ChecklistStore.Load(Open());
        store.Checklist.DeleteSection(_work, store.Checklist.AddSection("Home").Id);
        store.Save();

        Assert.True(Correct(AcrossFourAm));

        Assert.Equal(tomorrow, Stored.OneOffItems.Single().Day);
    }

    [Fact]
    public void A_moved_item_that_was_checked_is_checked_today_and_on_no_day_that_has_not_come()
    {
        Clock.Advance(AcrossFourAm);
        var call = AddOneOff();
        var stretch = AddEveryDay();
        List.SetDone(List.Today, ItemKind.OneOff, call.Id, done: true);
        List.SetDone(List.Today, ItemKind.Routine, stretch.Id, done: true);
        _store.Save();

        Assert.True(Correct(AcrossFourAm));

        var list = Stored;
        Assert.Equal(["[x] Call", "[x] Stretch"], Shown(list.GetToday()));
        Assert.Equal(Today, list.OneOffItems.Single().DoneOn);
        // Tomorrow the one-off item is gone, as done, and the every-day item is fresh.
        Assert.Equal(["[ ] Stretch"], Shown(list.GetDay(Today.AddDays(1))));
        var today = list.RoutineChecks.Single(c => c.Day == Today);
        Assert.Equal((true, UtcNow), (today.IsDone, today.DoneAtUtc));
        // The check of the wrong day is cleared and not deleted, or nobody could check the item on that day.
        var wrongDay = list.RoutineChecks.Single(c => c.Day == Today.AddDays(1));
        Assert.Equal((false, null, false), (wrongDay.IsDone, wrongDay.DoneAtUtc, wrongDay.IsRemoved));
        Assert.Equal(0L, Sql("SELECT count(*) FROM RoutineCheck WHERE IsDeleted"));
        Assert.All(WaitingFields(), f => Assert.Equal(UtcNow, f.ChangedAtUtc));
    }

    [Fact]
    public void A_moved_every_day_item_that_was_taken_off_its_day_or_stopped_stays_off()
    {
        Clock.Advance(AcrossFourAm);
        var stretch = AddEveryDay();
        var walk = AddEveryDay("Walk");
        List.RemoveRoutineItemFromDay(List.Today, stretch.Id);
        List.StopRepeating(List.Today, walk.Id);
        _store.Save();

        Assert.True(Correct(AcrossFourAm));

        var list = Stored;
        Assert.Empty(Shown(list.GetToday()));
        // Taken off one day only, so it is back tomorrow. The stopped one shows on no day.
        Assert.Equal(["[ ] Stretch"], Shown(list.GetDay(Today.AddDays(1))));
        Assert.Equal(Today.AddDays(-1), list.RoutineItems.Single(i => i.Id == walk.Id).EndsOn);
    }

    [Fact]
    public void A_moved_item_keeps_its_timer_time_on_today()
    {
        Clock.Advance(AcrossFourAm);
        var call = AddOneOff();
        var engine = new TimerEngine(List, _store.DeviceId);
        _store.Save(engine.Start(ItemKind.OneOff, call.Id, TimerSetup.Countdown(30), rememberSetup: true));
        Clock.Advance(TimeSpan.FromMinutes(10));
        _store.Save(engine.Stop());
        Assert.Equal(Today.AddDays(1), Stored.TimeEntries.Single().Day);

        Assert.True(Correct(AcrossFourAm));

        var list = Stored;
        var entry = Assert.Single(list.TimeEntries);
        Assert.Equal((Today, 600), (entry.Day, entry.Seconds));
        var item = list.GetToday().Sections.Single().Items.Single();
        Assert.Equal((600, TimerSetup.Countdown(30)), (item.LoggedSeconds, item.TimerSetup));
    }

    /// <summary>The clock is 3 days ahead: 9:00 AM on the 25th and then on the 26th, both well after 4:00 AM.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_check_from_before_the_last_day_that_the_wrong_clock_showed_is_not_todays(bool isTakenOff)
    {
        var lead = TimeSpan.FromDays(3);
        Clock.Advance(lead);
        var stretch = AddEveryDay();
        var call = AddOneOff();
        if (isTakenOff)
        {
            List.RemoveRoutineItemFromDay(List.Today, stretch.Id);
        }
        else
        {
            List.SetDone(List.Today, ItemKind.Routine, stretch.Id, done: true);
        }

        List.SetDone(List.Today, ItemKind.OneOff, call.Id, done: true);
        _store.Save();
        Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(["[ ] Stretch"], Shown(List.GetToday()));
        AddOneOff("Something else");

        Assert.True(Correct(lead));

        var list = Stored;
        Assert.Equal(Today.AddDays(1), list.Today);
        // The one-off item was done, on whatever day, and does not come back as undone.
        Assert.Equal(["[ ] Stretch", "[x] Call", "[ ] Something else"], Shown(list.GetToday()));
        Assert.Equal(0, list.GetToday().Sections.Single().Items.Single(i => i.Id == stretch.Id).Streak!.DaysDone);
        Assert.Equal(list.Today, list.OneOffItems.Single(i => i.Id == call.Id).DoneOn);
        Assert.All(list.RoutineChecks, c => Assert.Equal((false, null, false), (c.IsDone, c.DoneAtUtc, c.IsRemoved)));
    }

    /// <summary>The clock is 3 days ahead: 9:00 AM on the 25th and then on the 26th, both well after 4:00 AM.</summary>
    [Fact]
    public void A_check_made_on_the_last_day_that_the_wrong_clock_showed_is_todays()
    {
        var lead = TimeSpan.FromDays(3);
        Clock.Advance(lead);
        var stretch = AddEveryDay();
        AddEveryDay("Walk");
        Clock.Advance(TimeSpan.FromDays(1));
        List.SetDone(List.Today, ItemKind.Routine, stretch.Id, done: true);
        _store.Save();

        Assert.True(Correct(lead));

        var list = Stored;
        Assert.Equal(["[x] Stretch", "[ ] Walk"], Shown(list.GetToday()));
        Assert.Equal(["[ ] Stretch", "[ ] Walk"], Shown(list.GetDay(Today.AddDays(4))));
        Assert.Equal(1, list.GetToday().Sections.Single().Items.Single(i => i.Id == stretch.Id).Streak!.DaysDone);
    }

    /// <summary>The timer starts at 5:00 AM on the 23rd by the wrong clock, across 4:00 AM, and goes on at 9:10 AM on the 22nd.</summary>
    [Theory]
    [InlineData(ItemKind.OneOff, true)]
    [InlineData(ItemKind.OneOff, false)]
    [InlineData(ItemKind.Routine, true)]
    [InlineData(ItemKind.Routine, false)]
    public void A_paused_timer_of_a_moved_item_logs_its_time_on_today(ItemKind kind, bool finishes)
    {
        Clock.Advance(AcrossFourAm);
        var id = kind == ItemKind.OneOff ? AddOneOff().Id : AddEveryDay().Id;
        var engine = new TimerEngine(List, _store.DeviceId);
        _store.Save(engine.Start(kind, id, TimerSetup.Countdown(30)));
        Clock.Advance(TimeSpan.FromMinutes(10));
        _store.Save(engine.Pause());
        var paused = _store.LoadTimer()!;

        Assert.True(Correct(AcrossFourAm));

        var store = ChecklistStore.Load(Open());
        // Nothing else of the timer has changed.
        Assert.Equal(paused with { StartedAtUtc = UtcNow }, store.LoadTimer());
        engine = new TimerEngine(store.Checklist, store.DeviceId, store.LoadTimer());
        store.Save(engine.Resume());
        Assert.Equal(TimeSpan.FromMinutes(20), engine.TimeLeft);
        Clock.Advance(TimeSpan.FromMinutes(finishes ? 20 : 5));
        store.Save(finishes ? engine.Tick() : engine.Stop());

        var list = Stored;
        var entry = Assert.Single(list.TimeEntries);
        Assert.Equal((Today, finishes ? 1800 : 900, finishes), (entry.Day, entry.Seconds, entry.Finished));
        var item = list.GetToday().Sections.Single().Items.Single();
        Assert.Equal((finishes, finishes ? 1800 : 900), (item.IsDone, item.LoggedSeconds));
        Assert.DoesNotContain(list.RoutineChecks, c => c.Day != Today);
    }

    /// <summary>
    /// The timer starts at 5:00 AM on the 23rd by the wrong clock, across 4:00 AM. The clock is set right, and the person
    /// uses the timer from 9:10 AM on the 22nd, all before the app has synced and moved the item.
    /// </summary>
    [Theory]
    [InlineData(ItemKind.OneOff, true)]
    [InlineData(ItemKind.OneOff, false)]
    [InlineData(ItemKind.Routine, true)]
    [InlineData(ItemKind.Routine, false)]
    public void A_timer_used_after_the_correction_and_before_the_sync_logs_its_time_on_today(ItemKind kind, bool finishes)
    {
        Clock.Advance(AcrossFourAm);
        var id = kind == ItemKind.OneOff ? AddOneOff().Id : AddEveryDay().Id;
        var engine = new TimerEngine(List, _store.DeviceId);
        _store.Save(engine.Start(kind, id, TimerSetup.Countdown(30)));
        Clock.Advance(TimeSpan.FromMinutes(10));
        _store.Save(engine.Pause());
        Clock.Advance(-AcrossFourAm);

        FinishOrStop(engine, finishes);
        Assert.True(_store.Sync.RestampFromFuture(Ana));

        var list = Stored;
        var entry = Assert.Single(list.TimeEntries);
        Assert.Equal((Today, finishes ? 1800 : 600), (entry.Day, entry.Seconds));
        var item = list.GetToday().Sections.Single().Items.Single();
        Assert.Equal((finishes, finishes ? 1800 : 600), (item.IsDone, item.LoggedSeconds));
        Assert.DoesNotContain(list.RoutineChecks, c => c.Day != Today && c.IsDone);
    }

    /// <summary>
    /// The clock is 3 days ahead: 9:00 AM on the 25th and then on the 26th, both well after 4:00 AM. The timer is of the
    /// 25th, and the 26th is the last day shown. It finishes on the 23rd, once the clock is right and before the sync.
    /// </summary>
    [Fact]
    public void A_timer_of_an_earlier_shown_day_that_finishes_after_the_correction_checks_its_item_today()
    {
        var lead = TimeSpan.FromDays(3);
        Clock.Advance(lead);
        var stretch = AddEveryDay();
        var engine = new TimerEngine(List, _store.DeviceId);
        _store.Save(engine.Start(ItemKind.Routine, stretch.Id, TimerSetup.Countdown(30)));
        Clock.Advance(TimeSpan.FromMinutes(10));
        _store.Save(engine.Pause());
        Clock.Advance(TimeSpan.FromDays(1));
        AddOneOff();
        Clock.Advance(-lead);

        FinishOrStop(engine, finishes: true);
        Assert.True(_store.Sync.RestampFromFuture(Ana));

        var list = Stored;
        Assert.Equal(["[x] Stretch", "[ ] Call"], Shown(list.GetToday()));
        Assert.Equal(list.Today, Assert.Single(list.RoutineChecks, c => c.IsDone).Day);
        Assert.Equal(list.Today, Assert.Single(list.TimeEntries).Day);
    }

    /// <summary>Goes on with a paused timer that has 20 minutes left until it finishes, or stops it as it is.</summary>
    private void FinishOrStop(TimerEngine engine, bool finishes)
    {
        if (finishes)
        {
            _store.Save(engine.Resume());
            Clock.Advance(TimeSpan.FromMinutes(20));
        }

        _store.Save(finishes ? engine.Tick() : engine.Stop());
        Assert.Null(engine.Current);
    }

    /// <summary>A timer that was not paused: 5:00 AM on the 23rd by the wrong clock, across 4:00 AM.</summary>
    [Fact]
    public void A_running_timer_of_a_moved_item_belongs_to_today()
    {
        Clock.Advance(AcrossFourAm);
        var call = AddOneOff();
        _store.Save(new TimerEngine(List, _store.DeviceId).Start(ItemKind.OneOff, call.Id, TimerSetup.Countdown(30)));
        var running = _store.LoadTimer()!;

        Assert.True(Correct(AcrossFourAm));

        Assert.Equal(running with { StartedAtUtc = UtcNow }, _store.LoadTimer());
    }

    /// <summary>The item was there before the clock went wrong, so its timer stays on the 23rd, like its logged time.</summary>
    [Fact]
    public void A_timer_of_an_older_item_keeps_the_day_of_the_wrong_clock()
    {
        var call = AddOneOff();
        Clock.Advance(AcrossFourAm);
        var engine = new TimerEngine(List, _store.DeviceId);
        _store.Save(engine.Start(ItemKind.OneOff, call.Id, TimerSetup.Countdown(30)));
        _store.Save(engine.Pause());
        var paused = _store.LoadTimer();

        Assert.True(Correct(AcrossFourAm));

        Assert.Equal(paused, _store.LoadTimer());
    }

    [Fact]
    public void A_moved_item_keeps_the_section_it_was_moved_to()
    {
        Clock.Advance(AcrossFourAm);
        AddOneOff();
        var home = List.AddSection("Home").Id;
        List.DeleteSection(_work, home);
        _store.Save();

        Assert.True(Correct(AcrossFourAm));

        var section = Assert.Single(Stored.GetToday().Sections);
        Assert.Equal(("Home", "Call"), (section.Name, section.Items.Single().Title));
    }

    /// <summary>What is not part of this: only items that move take their checks and their time with them.</summary>
    [Fact]
    public void Checks_and_time_on_an_older_item_keep_the_day_of_the_wrong_clock()
    {
        var call = AddOneOff();
        var stretch = AddEveryDay();
        Clock.Advance(AcrossFourAm);
        var tomorrow = List.Today;
        List.SetDone(tomorrow, ItemKind.Routine, stretch.Id, done: true);
        var engine = new TimerEngine(List, _store.DeviceId);
        _store.Save(engine.Start(ItemKind.OneOff, call.Id, TimerSetup.Countdown(30)));
        Clock.Advance(TimeSpan.FromMinutes(10));
        _store.Save(engine.Stop());
        List.SetDone(tomorrow, ItemKind.OneOff, call.Id, done: true);
        _store.Save();

        Assert.True(Correct(AcrossFourAm));

        var list = Stored;
        Assert.Equal((Today, tomorrow), (list.OneOffItems.Single().Day, list.OneOffItems.Single().DoneOn));
        Assert.Equal(tomorrow, list.RoutineChecks.Single().Day);
        Assert.Equal(tomorrow, list.TimeEntries.Single().Day);
    }

    private static IEnumerable<string> Shown(DayList day) =>
        day.Sections.SelectMany(s => s.Items).Select(i => $"{(i.IsDone ? "[x]" : "[ ]")} {i.Title}");

    private void SetDay(string table, Guid id, string field, DateOnly day)
    {
        Sql($"UPDATE {table} SET {field} = '{day:yyyy-MM-dd}' WHERE upper(Id) = '{id.ToString().ToUpperInvariant()}'");
        Assert.Equal($"{day:yyyy-MM-dd}", Sql($"SELECT {field} FROM {table} WHERE upper(Id) = '{id.ToString().ToUpperInvariant()}'"));
    }

    /// <summary>Every synced row with its sync columns, as text.</summary>
    private List<string> Rows()
    {
        using var context = Open().CreateContext();
        List<string> rows = [];
        foreach (var table in SyncTable.All.Values)
        {
            using var command = context.Database.GetDbConnection().CreateCommand();
            context.Database.OpenConnection();
            command.CommandText = $"SELECT * FROM {table.Name} ORDER BY Id";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                rows.Add(table.Name + ": " + string.Join(", ", Enumerable.Range(0, reader.FieldCount).Select(i => $"{reader.GetName(i)}={reader.GetValue(i)}")));
            }
        }

        return rows;
    }
}
