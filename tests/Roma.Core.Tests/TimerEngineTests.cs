using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Core.Tests;

public class TimerEngineTests
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);
    private static readonly DateOnly Dec23 = new(2026, 12, 23);
    private static readonly Guid Device = Guid.NewGuid();
    private static readonly TimerSetup HalfHour = TimerSetup.Countdown(30);
    private static readonly TimerSetup TwoRounds = TimerSetup.FocusRounds(25, 5, 2);

    private readonly TestClock _clock = TestClock.At(2026, 12, 22);
    private readonly Checklist _list;
    private readonly RoutineItem _guitar;
    private readonly OneOffItem _call;
    private readonly TimerEngine _engine;

    public TimerEngineTests()
    {
        _list = new Checklist(_clock);
        var work = _list.AddSection("Work");
        _guitar = _list.AddRoutineItem(Dec22, work.Id, "Guitar");
        _call = _list.AddOneOffItem(Dec22, work.Id, "Call the bank");
        _engine = new TimerEngine(_list, Device);
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    private void Minutes(double minutes) => _clock.Advance(TimeSpan.FromMinutes(minutes));

    private void LocalTime(int day, int hour, int minute) =>
        _clock.Now = new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(-6));

    private TimerUpdate StartGuitar(TimerSetup setup) => _engine.Start(ItemKind.Routine, _guitar.Id, setup);

    private bool IsDone(DateOnly day, Guid id) => _list.GetDay(day).Sections.SelectMany(s => s.Items).Single(i => i.Id == id).IsDone;

    private static List<TimeEntry> Entries(TimerUpdate update) => [.. update.Rows.OfType<TimeEntry>()];

    private static TimerRun Run(TimerUpdate update) => update.Rows.OfType<TimerRun>().Last();

    private static void AssertNothing(TimerUpdate update)
    {
        Assert.Empty(update.Events);
        Assert.Empty(update.Rows);
    }

    [Fact]
    public void A_countdown_is_one_focus_phase()
    {
        Assert.Equal(new TimerPhase(true, 1, TimeSpan.FromMinutes(30), true), TimerPhase.At(HalfHour, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimerPhase.At(HalfHour, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimerPhase.At(HalfHour, -1));
    }

    [Fact]
    public void Rounds_are_focus_and_break_with_no_break_after_the_last_round()
    {
        Assert.Equal(new TimerPhase(true, 1, TimeSpan.FromMinutes(25), false), TimerPhase.At(TwoRounds, 0));
        Assert.Equal(new TimerPhase(false, 1, TimeSpan.FromMinutes(5), false), TimerPhase.At(TwoRounds, 1));
        Assert.Equal(new TimerPhase(true, 2, TimeSpan.FromMinutes(25), true), TimerPhase.At(TwoRounds, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimerPhase.At(TwoRounds, 3));
    }

    [Fact]
    public void Starting_stores_an_absolute_end_time_and_time_left_follows_the_clock()
    {
        var run = Assert.IsType<TimerRun>(Assert.Single(StartGuitar(HalfHour).Rows));

        Assert.Equal(run, _engine.Current);
        Assert.Equal(TimerRunState.Running, run.State);
        Assert.Equal(Device, run.DeviceId);
        Assert.Equal(UtcNow, run.StartedAtUtc);
        Assert.Equal(UtcNow.AddMinutes(30), run.PhaseEndsAtUtc);
        Assert.Equal(DateTimeKind.Utc, run.PhaseEndsAtUtc.Kind);

        Minutes(12.5);

        Assert.Equal(TimeSpan.FromMinutes(17.5), _engine.TimeLeft);
        AssertNothing(_engine.Tick());
    }

    [Fact]
    public void Finishing_a_countdown_logs_it_checks_the_item_and_reports_it_once()
    {
        var started = UtcNow;
        var run = Run(StartGuitar(HalfHour));
        Minutes(30);

        var update = _engine.Tick();

        var ended = started.AddMinutes(30);
        Assert.Equal(new TimerEvent(TimerEventKind.TimerFinished, ItemKind.Routine, _guitar.Id, TimerPhase.At(HalfHour, 0), ended), Assert.Single(update.Events));
        Assert.Equal(
            new TimeEntry
            {
                Id = NameBasedGuid.ForTimeEntry(run.Id, 0), ItemId = _guitar.Id, ItemKind = ItemKind.Routine, Day = Dec22,
                StartedAtUtc = started, EndedAtUtc = ended, Seconds = 1800, DeviceId = Device, Finished = true,
            },
            Assert.Single(Entries(update)));
        Assert.Equal(_list.RoutineChecks.Single(), Assert.Single(update.Rows.OfType<RoutineCheck>()));
        Assert.Equal(ended, _list.RoutineChecks.Single().DoneAtUtc);
        Assert.Equal(TimerRunState.Finished, Run(update).State);
        Assert.True(IsDone(Dec22, _guitar.Id));
        Assert.Null(_engine.Current);
        Assert.Null(_engine.Phase);
        Assert.Equal(TimeSpan.Zero, _engine.TimeLeft);

        AssertNothing(_engine.Tick());
        AssertNothing(_engine.Stop());
    }

    [Fact]
    public void Rounds_log_each_focus_phase_but_no_break_and_check_the_item_only_at_the_end()
    {
        var started = UtcNow;
        StartGuitar(TwoRounds);

        Minutes(25);
        var focus = _engine.Tick();
        Assert.Equal(1500, Assert.Single(Entries(focus)).Seconds);
        Assert.Equal(TimerEventKind.PhaseEnded, Assert.Single(focus.Events).Kind);
        Assert.True(focus.Events[0].Phase.IsFocus);
        Assert.False(_engine.Phase!.IsFocus);
        Assert.Equal(TimeSpan.FromMinutes(5), _engine.TimeLeft);

        Minutes(5);
        var rest = _engine.Tick();
        Assert.Empty(Entries(rest));
        Assert.False(Assert.Single(rest.Events).Phase.IsFocus);
        Assert.Equal(2, _engine.Phase!.Round);
        Assert.False(IsDone(Dec22, _guitar.Id));

        Minutes(25);
        var last = _engine.Tick();
        Assert.Equal(started.AddMinutes(30), Assert.Single(Entries(last)).StartedAtUtc);
        Assert.Equal(TimerEventKind.TimerFinished, Assert.Single(last.Events).Kind);
        Assert.True(IsDone(Dec22, _guitar.Id));
    }

    [Fact]
    public void A_sleep_past_every_phase_gives_the_same_result_as_ticking_every_second()
    {
        var run = Run(StartGuitar(TwoRounds));
        var awakeClock = new TestClock(_clock.Now, _clock.LocalTimeZone);
        var awakeList = new Checklist(awakeClock, _list.Sections, _list.RoutineItems, _list.RoutineChecks, _list.OneOffItems);
        var awake = new TimerEngine(awakeList, Device, run);
        var awakeUpdates = new List<TimerUpdate>();
        for (var second = 0; second < 55 * 60; second++)
        {
            awakeClock.Advance(TimeSpan.FromSeconds(1));
            awakeUpdates.Add(awake.Tick());
        }

        _clock.Advance(TimeSpan.FromHours(9));
        var slept = _engine.Tick();

        Assert.Equal(3, slept.Events.Count);
        Assert.Equal(awakeUpdates.SelectMany(u => u.Events), slept.Events);
        Assert.Equal(awakeUpdates.SelectMany(Entries), Entries(slept));
        Assert.Equal(Run(awakeUpdates[^1]), Run(slept));
        Assert.Equal(awakeList.RoutineChecks, _list.RoutineChecks);
    }

    [Fact]
    public void A_sleep_into_a_later_phase_leaves_the_right_time_in_it()
    {
        StartGuitar(TwoRounds);
        Minutes(37);

        var update = _engine.Tick();

        Assert.Equal(2, update.Events.Count);
        Assert.Equal(TimeSpan.FromMinutes(18), _engine.TimeLeft);
        Assert.Equal(2, _engine.Phase!.Round);
    }

    [Fact]
    public void A_paused_timer_never_advances_and_resume_moves_the_end_time()
    {
        var started = UtcNow;
        StartGuitar(HalfHour);
        Minutes(10);
        var paused = Run(_engine.Pause());
        Assert.Equal(TimerRunState.Paused, paused.State);
        Assert.Equal(UtcNow, paused.PausedAtUtc);

        _clock.Advance(TimeSpan.FromHours(3));
        AssertNothing(_engine.Tick());
        Assert.Equal(TimeSpan.FromMinutes(20), _engine.TimeLeft);

        var resumed = Run(_engine.Resume());
        Assert.Equal(TimerRunState.Running, resumed.State);
        Assert.Null(resumed.PausedAtUtc);
        Assert.Equal(3 * 60 * 60, resumed.PausedTotalSeconds);
        Assert.Equal(started.AddMinutes(30).AddHours(3), resumed.PhaseEndsAtUtc);

        Minutes(20);
        var entry = Assert.Single(Entries(_engine.Tick()));
        Assert.Equal(started, entry.StartedAtUtc);
        Assert.Equal(UtcNow, entry.EndedAtUtc);
        Assert.Equal(1800, entry.Seconds);
    }

    [Fact]
    public void Pauses_add_up_and_a_later_round_still_logs_its_real_start()
    {
        StartGuitar(TwoRounds);
        Minutes(5);
        _engine.Pause();
        Minutes(7);
        _engine.Resume();
        Minutes(20 + 5);
        _engine.Tick();
        var secondRound = UtcNow;

        foreach (var pause in new[] { 2, 3 })
        {
            Minutes(4);
            _engine.Pause();
            Minutes(pause);
            _engine.Resume();
        }

        Assert.Equal(5 * 60, _engine.Current!.PausedTotalSeconds);
        Minutes(17);
        var entry = Assert.Single(Entries(_engine.Tick()));
        Assert.Equal(secondRound, entry.StartedAtUtc);
        Assert.Equal(1500, entry.Seconds);
    }

    [Fact]
    public void Resuming_after_the_computer_clock_was_set_back_keeps_the_time_left()
    {
        StartGuitar(HalfHour);
        Minutes(10);
        _engine.Pause();
        Minutes(-60);

        _engine.Resume();

        Assert.Equal(TimeSpan.FromMinutes(20), _engine.TimeLeft);
        Assert.Equal(0, _engine.Current!.PausedTotalSeconds);
    }

    [Theory]
    [InlineData(-60, 20, 30)]
    [InlineData(-15, 20, 30)]
    [InlineData(-60, 5, 15)]
    [InlineData(-15, 5, 15)]
    public void An_entry_spans_its_focus_time_after_the_computer_clock_was_set_back(int clockChange, int minutesAfterResume, int focusMinutes)
    {
        StartGuitar(HalfHour);
        Minutes(10);
        _engine.Pause();
        Minutes(clockChange);
        _engine.Resume();
        Minutes(minutesAfterResume);

        var entry = Assert.Single(Entries(_engine.Stop()));

        Assert.Equal(UtcNow, entry.EndedAtUtc);
        Assert.Equal(UtcNow.AddMinutes(-focusMinutes), entry.StartedAtUtc);
        Assert.Equal(focusMinutes * 60, entry.Seconds);
    }

    [Fact]
    public void Pausing_after_the_end_was_missed_finishes_the_timer_instead()
    {
        StartGuitar(HalfHour);
        Minutes(45);

        var update = _engine.Pause();

        Assert.Equal(TimerRunState.Finished, Run(update).State);
        Assert.Null(_engine.Current);
    }

    [Fact]
    public void Stopping_logs_the_focus_time_so_far_and_leaves_the_item_unchecked()
    {
        var started = UtcNow;
        StartGuitar(HalfHour);
        Minutes(10);

        var update = _engine.Stop();

        Assert.Empty(update.Events);
        var entry = Assert.Single(Entries(update));
        Assert.Equal((started, UtcNow, 600, false), (entry.StartedAtUtc, entry.EndedAtUtc, entry.Seconds, entry.Finished));
        Assert.Equal(TimerRunState.Stopped, Run(update).State);
        Assert.Null(_engine.Current);
        Assert.False(IsDone(Dec22, _guitar.Id));
    }

    [Fact]
    public void Stopping_a_paused_timer_does_not_log_the_pause()
    {
        StartGuitar(HalfHour);
        Minutes(10);
        _engine.Pause();
        var pausedAt = UtcNow;
        _clock.Advance(TimeSpan.FromHours(24));

        var entry = Assert.Single(Entries(_engine.Stop()));

        Assert.Equal(600, entry.Seconds);
        Assert.Equal(pausedAt, entry.EndedAtUtc);
        Assert.Equal(Dec22, entry.Day);
    }

    [Fact]
    public void Stopping_in_a_break_logs_nothing_more()
    {
        StartGuitar(TwoRounds);
        Minutes(25);
        _engine.Tick();
        Minutes(2);

        var update = _engine.Stop();

        Assert.Empty(Entries(update));
        Assert.Equal(TimerRunState.Stopped, Run(update).State);
    }

    [Fact]
    public void Starting_another_timer_stops_the_first_and_leaves_its_item_unchecked()
    {
        var first = Run(StartGuitar(HalfHour));
        Minutes(10);

        var update = _engine.Start(ItemKind.OneOff, _call.Id, HalfHour);

        var entry = Assert.Single(Entries(update));
        Assert.Equal((_guitar.Id, 600, false), (entry.ItemId, entry.Seconds, entry.Finished));
        var runs = update.Rows.OfType<TimerRun>().ToList();
        Assert.Equal([(first.Id, TimerRunState.Stopped), (_engine.Current!.Id, TimerRunState.Running)], runs.Select(r => (r.Id, r.State)));
        Assert.Equal(_call.Id, _engine.Current.ItemId);
        Assert.False(IsDone(Dec22, _guitar.Id));
    }

    [Fact]
    public void Starting_another_timer_after_a_missed_end_finishes_the_first()
    {
        StartGuitar(HalfHour);
        Minutes(40);

        var update = _engine.Start(ItemKind.OneOff, _call.Id, HalfHour);

        Assert.Equal(TimerEventKind.TimerFinished, Assert.Single(update.Events).Kind);
        Assert.True(Assert.Single(Entries(update)).Finished);
        Assert.True(IsDone(Dec22, _guitar.Id));
        Assert.Equal(UtcNow, _engine.Current!.StartedAtUtc);
    }

    [Fact]
    public void Starting_an_item_that_the_missed_end_takes_off_today_only_catches_up()
    {
        LocalTime(22, 23, 0);
        _engine.Start(ItemKind.OneOff, _call.Id, HalfHour);
        LocalTime(23, 9, 0);

        var update = _engine.Start(ItemKind.OneOff, _call.Id, TwoRounds, rememberSetup: true);

        Assert.Null(_engine.Current);
        Assert.Equal(TimerEventKind.TimerFinished, Assert.Single(update.Events).Kind);
        Assert.Equal((Dec22, 1800, true), Entries(update).Select(e => (e.Day, e.Seconds, e.Finished)).Single());
        Assert.Equal(TimerRunState.Finished, Assert.Single(update.Rows.OfType<TimerRun>()).State);
        var item = Assert.Single(update.Rows.OfType<OneOffItem>());
        Assert.Equal(Dec22, item.DoneOn);
        Assert.Null(item.TimerSetup);
        Assert.Equal(item, Assert.Single(_list.OneOffItems));
    }

    [Fact]
    public void Starting_an_item_that_is_not_on_today_changes_nothing()
    {
        var run = Run(StartGuitar(HalfHour));
        Minutes(40);

        Assert.Throws<InvalidOperationException>(() => _engine.Start(ItemKind.OneOff, Guid.NewGuid(), HalfHour, rememberSetup: true));

        Assert.Equal(run, _engine.Current);
        Assert.False(IsDone(Dec22, _guitar.Id));
    }

    [Fact]
    public void The_setup_is_saved_on_the_item_only_when_asked()
    {
        Assert.Single(StartGuitar(HalfHour).Rows);
        Assert.Null(_list.RoutineItems.Single().TimerSetup);

        var routine = _engine.Start(ItemKind.Routine, _guitar.Id, HalfHour, rememberSetup: true);
        Assert.Equal(HalfHour, Assert.Single(routine.Rows.OfType<RoutineItem>()).TimerSetup);
        Assert.Equal(HalfHour, _list.RoutineItems.Single().TimerSetup);

        var oneOff = _engine.Start(ItemKind.OneOff, _call.Id, TwoRounds, rememberSetup: true);
        Assert.Equal(TwoRounds, Assert.Single(oneOff.Rows.OfType<OneOffItem>()).TimerSetup);
    }

    [Fact]
    public void The_same_call_twice_in_a_row_logs_nothing_twice()
    {
        StartGuitar(HalfHour);
        Assert.Empty(Entries(StartGuitar(HalfHour)));
        Minutes(10);
        _engine.Pause();
        Minutes(1);
        AssertNothing(_engine.Pause());
        _engine.Resume();
        var resumed = _engine.Current;
        Minutes(1);
        AssertNothing(_engine.Resume());
        Assert.Equal(resumed, _engine.Current);

        Assert.Equal(660, Assert.Single(Entries(_engine.Stop())).Seconds);
        AssertNothing(_engine.Stop());
        AssertNothing(_engine.Resume());
        AssertNothing(_engine.Pause());
    }

    [Fact]
    public void A_restart_goes_on_from_the_stored_times()
    {
        var run = Run(StartGuitar(HalfHour));
        Minutes(12);

        var restarted = new TimerEngine(_list, Device, run);

        Assert.Equal(TimeSpan.FromMinutes(18), restarted.TimeLeft);
        AssertNothing(restarted.Tick());
        Assert.Null(new TimerEngine(_list, Device, run with { State = TimerRunState.Stopped }).Current);
        Assert.Null(new TimerEngine(_list, Device, run with { State = TimerRunState.Finished }).Current);
        Assert.Throws<ArgumentException>(() => new TimerEngine(_list, Guid.NewGuid(), run));
    }

    [Fact]
    public void A_finish_processed_twice_after_a_restart_makes_the_same_entries_and_one_check()
    {
        var run = Run(StartGuitar(TwoRounds));
        _clock.Advance(TimeSpan.FromHours(1));
        var first = new TimerEngine(_list, Device, run).Tick();
        var check = Assert.Single(_list.RoutineChecks);
        _clock.Advance(TimeSpan.FromHours(1));

        var second = new TimerEngine(_list, Device, run).Tick();

        Assert.Equal(2, Entries(first).Count);
        Assert.Equal(Entries(first), Entries(second));
        Assert.Empty(second.Rows.OfType<RoutineCheck>());
        Assert.Equal(check, Assert.Single(_list.RoutineChecks));
    }

    [Theory]
    [InlineData(3, 45, 22)]
    [InlineData(3, 59, 22)]
    [InlineData(4, 0, 23)]
    public void Time_and_check_belong_to_the_day_the_timer_was_started_on(int startHour, int startMinute, int expectedDay)
    {
        LocalTime(23, startHour, startMinute);
        StartGuitar(HalfHour);
        Minutes(30);

        var day = new DateOnly(2026, 12, expectedDay);
        Assert.Equal(day, Assert.Single(Entries(_engine.Tick())).Day);
        Assert.Equal(day, Assert.Single(_list.RoutineChecks).Day);
        Assert.Equal(day == Dec23, IsDone(Dec23, _guitar.Id));
    }

    [Fact]
    public void A_timer_stopped_after_4_AM_logs_its_time_on_the_day_it_was_started_on()
    {
        LocalTime(23, 3, 45);
        StartGuitar(HalfHour);
        Minutes(20);

        Assert.Equal(Dec22, Assert.Single(Entries(_engine.Stop())).Day);
    }

    [Fact]
    public void A_finish_noticed_on_a_later_day_checks_the_past_day_which_stays_closed_to_people()
    {
        LocalTime(22, 23, 0);
        StartGuitar(HalfHour);
        LocalTime(23, 9, 0);

        _engine.Tick();

        Assert.True(IsDone(Dec22, _guitar.Id));
        Assert.False(IsDone(Dec23, _guitar.Id));
        Assert.Throws<DayIsReadOnlyException>(() => _list.SetDone(Dec22, ItemKind.Routine, _guitar.Id, false));
    }

    [Fact]
    public void A_one_off_finish_noticed_on_a_later_day_does_not_carry_over()
    {
        LocalTime(22, 23, 0);
        _engine.Start(ItemKind.OneOff, _call.Id, HalfHour);
        LocalTime(23, 9, 0);

        var update = _engine.Tick();

        Assert.Equal(Dec22, Assert.Single(update.Rows.OfType<OneOffItem>()).DoneOn);
        Assert.DoesNotContain(_list.GetToday().Sections.SelectMany(s => s.Items), i => i.Id == _call.Id);
    }

    // The time the engine logs is counted in the checklist at once, for the streak line and the past days.

    private DayItem Guitar(DateOnly day) => _list.GetDay(day).Sections.SelectMany(s => s.Items).Single(i => i.Id == _guitar.Id);

    [Fact]
    public void Stopping_counts_the_time_so_far_for_today_and_this_week_at_once()
    {
        StartGuitar(HalfHour);
        Minutes(10);
        Assert.Equal(0, Guitar(Dec22).LoggedSeconds);

        var entry = Assert.Single(Entries(_engine.Stop()));

        Assert.Equal(entry, Assert.Single(_list.TimeEntries));
        Assert.Equal(600, Guitar(Dec22).LoggedSeconds);
        Assert.Equal(new RoutineStreak(0, 600), Guitar(Dec22).Streak);
    }

    [Fact]
    public void Finishing_counts_the_time_and_the_day_done_at_once()
    {
        StartGuitar(HalfHour);
        Minutes(30);

        _engine.Tick();

        Assert.Equal(1800, Guitar(Dec22).LoggedSeconds);
        Assert.Equal(new RoutineStreak(1, 1800), Guitar(Dec22).Streak);
    }

    [Fact]
    public void Each_focus_round_is_counted_as_it_ends_and_breaks_are_not()
    {
        StartGuitar(TwoRounds);
        Minutes(25);
        _engine.Tick();
        Assert.Equal(1500, Guitar(Dec22).LoggedSeconds);

        Minutes(5);
        _engine.Tick();
        Assert.Equal(1500, Guitar(Dec22).LoggedSeconds);

        Minutes(10);
        _engine.Stop();
        Assert.Equal(2100, Guitar(Dec22).LoggedSeconds);
        Assert.Equal(2, _list.TimeEntries.Count);
    }

    [Fact]
    public void Time_for_a_one_off_item_is_counted_on_its_row_at_once()
    {
        _engine.Start(ItemKind.OneOff, _call.Id, HalfHour);
        Minutes(12);

        _engine.Stop();

        Assert.Equal(720, _list.GetDay(Dec22).Sections.SelectMany(s => s.Items).Single(i => i.Id == _call.Id).LoggedSeconds);
    }

    [Fact]
    public void A_timer_that_runs_past_4_AM_counts_for_the_day_it_was_started_on_and_for_the_week_of_the_new_day()
    {
        LocalTime(23, 3, 45);
        StartGuitar(HalfHour);
        Minutes(30);

        _engine.Tick();

        Assert.Equal(Dec23, _list.Today);
        Assert.Equal(1800, Guitar(Dec22).LoggedSeconds);
        Assert.Equal(0, Guitar(Dec23).LoggedSeconds);
        // Tuesday's day done and time are among the last seven days and in the week of Wednesday.
        Assert.Equal(new RoutineStreak(1, 1800), Guitar(Dec23).Streak);
        var tuesday = _list.GetPastDays()[0];
        Assert.Equal((Dec22, 1, 1800), (tuesday.Day, tuesday.DoneCount, tuesday.LoggedSeconds));
    }

    [Fact]
    public void A_finish_processed_again_after_a_restart_is_counted_once()
    {
        StartGuitar(HalfHour);
        var run = _engine.Current;
        Minutes(30);
        _engine.Tick();

        // The finish was not saved, so the engine after the restart finds the timer running and finishes it again.
        new TimerEngine(_list, Device, run).Tick();

        Assert.Single(_list.TimeEntries);
        Assert.Equal(1800, Guitar(Dec22).LoggedSeconds);
    }

    [Fact]
    public void Rounds_across_4_AM_all_belong_to_the_day_the_timer_was_started_on()
    {
        LocalTime(23, 3, 30);
        StartGuitar(TwoRounds);
        LocalTime(23, 9, 0);

        Assert.Equal([Dec22, Dec22], Entries(_engine.Tick()).Select(e => e.Day));
        Assert.Equal(Dec22, Assert.Single(_list.RoutineChecks).Day);
    }

    [Fact]
    public void An_item_checked_by_hand_keeps_its_time_and_a_removed_item_still_logs()
    {
        StartGuitar(HalfHour);
        Minutes(5);
        _list.SetDone(Dec22, ItemKind.Routine, _guitar.Id, true);
        var check = _list.RoutineChecks.Single();
        Minutes(25);
        Assert.Empty(_engine.Tick().Rows.OfType<RoutineCheck>());
        Assert.Equal(check, _list.RoutineChecks.Single());

        _engine.Start(ItemKind.OneOff, _call.Id, HalfHour);
        _list.DeleteOneOffItem(Dec22, _call.Id);
        Minutes(30);
        var update = _engine.Tick();
        Assert.Single(Entries(update));
        Assert.Empty(update.Rows.OfType<OneOffItem>());
    }

    [Theory]
    [InlineData(3, 8, 1, -6)] // Clocks go from 2:00 to 3:00.
    [InlineData(11, 1, 1, -5)] // Clocks go from 2:00 back to 1:00.
    public void A_clock_change_during_a_run_does_not_change_its_length(int month, int day, int hour, int offset)
    {
        var clock = new TestClock(new DateTimeOffset(2026, month, day, hour, 45, 0, TimeSpan.FromHours(offset)), ZoneWithDst());
        var list = new Checklist(clock);
        var item = list.AddRoutineItem(list.Today, list.AddSection("Work").Id, "Guitar");
        var engine = new TimerEngine(list, Device);
        engine.Start(ItemKind.Routine, item.Id, HalfHour);

        clock.Advance(TimeSpan.FromMinutes(20));
        AssertNothing(engine.Tick());
        Assert.Equal(TimeSpan.FromMinutes(10), engine.TimeLeft);

        clock.Advance(TimeSpan.FromMinutes(10));
        var entry = Assert.Single(Entries(engine.Tick()));
        Assert.Equal(1800, entry.Seconds);
        Assert.Equal(new DateOnly(2026, month, day).AddDays(-1), entry.Day);
    }

    /// <summary>UTC-6 with an hour of summer time from the second Sunday of March to the first Sunday of November.</summary>
    private static TimeZoneInfo ZoneWithDst()
    {
        var twoAm = new DateTime(1, 1, 1, 2, 0, 0);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(twoAm, 3, 2, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(twoAm, 11, 1, DayOfWeek.Sunday));
        return TimeZoneInfo.CreateCustomTimeZone("Test DST", TimeSpan.FromHours(-6), "Test DST", "Test", "Test summer", [rule]);
    }
}
