using System.Diagnostics;
using System.Globalization;
using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Core.Tests;

/// <summary>
/// The streak and weekly time of routine items, logged time, and the past days.
/// The clock starts on Monday, December 14, 2026 at 9:00 AM, and weeks start on Monday unless a test says otherwise.
/// </summary>
public class HistoryTests
{
    private static readonly TimeSpan Minus6 = TimeSpan.FromHours(-6);

    private readonly TestClock _clock = TestClock.At(2026, 12, 14);
    private readonly Checklist _list;
    private readonly Section _work;

    public HistoryTests()
    {
        _list = new Checklist(_clock) { FirstDayOfWeek = DayOfWeek.Monday };
        _work = _list.AddSection("Work");
    }

    private static DateOnly Dec(int day) => new(2026, 12, day);

    private void GoTo(DateOnly day, int hour = 9, int minute = 0) =>
        _clock.Now = new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, minute)), Minus6);

    private RoutineItem AddRoutine(string title) => _list.AddRoutineItem(_list.Today, _work.Id, title);

    private OneOffItem AddOneOff(string title) => _list.AddOneOffItem(_list.Today, _work.Id, title);

    /// <summary>Goes to each of the days in turn and checks the item off there.</summary>
    private void CheckOn(RoutineItem item, params int[] decemberDays)
    {
        foreach (var day in decemberDays)
        {
            GoTo(Dec(day));
            _list.SetDone(_list.Today, ItemKind.Routine, item.Id, true);
        }
    }

    private static TimeEntry Entry(ItemKind kind, Guid itemId, DateOnly day, int seconds, Guid? id = null)
    {
        var started = new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), Minus6).UtcDateTime;
        return new TimeEntry
        {
            Id = id ?? Guid.NewGuid(),
            ItemId = itemId,
            ItemKind = kind,
            Day = day,
            StartedAtUtc = started,
            EndedAtUtc = started.AddSeconds(seconds),
            Seconds = seconds,
            DeviceId = Guid.Empty,
            Finished = true,
        };
    }

    private void Log(RoutineItem item, int decemberDay, int minutes) =>
        _list.AddTimeEntry(Entry(ItemKind.Routine, item.Id, Dec(decemberDay), minutes * 60));

    private void Log(OneOffItem item, int decemberDay, int minutes) =>
        _list.AddTimeEntry(Entry(ItemKind.OneOff, item.Id, Dec(decemberDay), minutes * 60));

    private static DayItem Item(DayList day, Guid id) => day.Sections.SelectMany(s => s.Items).Single(i => i.Id == id);

    private static bool Shows(DayList day, Guid id) => day.Sections.SelectMany(s => s.Items).Any(i => i.Id == id);

    private RoutineStreak Streak(RoutineItem item) => Item(_list.GetToday(), item.Id).Streak!;

    private static string Line(DaySummary day) =>
        string.Create(CultureInfo.InvariantCulture, $"{day.Day:MMM d}: {day.DoneCount} of {day.TotalCount}, {FocusTime.Describe(day.LoggedSeconds)}");

    // Streak: days done in the last 7 days

    [Fact]
    public void The_streak_counts_the_days_done_among_today_and_the_six_days_before()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14, 15, 17, 19, 20);

        // Dec 20 is the seventh day, so every day so far is counted.
        Assert.Equal(5, Streak(guitar).DaysDone);
        Assert.Equal(7, RoutineStreak.Days);
    }

    [Fact]
    public void Checking_today_counts_at_once_and_unchecking_takes_it_back()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14, 15);
        GoTo(Dec(16));
        Assert.Equal(2, Streak(guitar).DaysDone);

        _list.SetDone(Dec(16), ItemKind.Routine, guitar.Id, true);
        Assert.Equal(3, Streak(guitar).DaysDone);

        _list.SetDone(Dec(16), ItemKind.Routine, guitar.Id, false);
        Assert.Equal(2, Streak(guitar).DaysDone);
    }

    [Fact]
    public void A_day_done_drops_out_of_the_streak_on_the_eighth_day()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14);

        GoTo(Dec(20));
        Assert.Equal(1, Streak(guitar).DaysDone);

        GoTo(Dec(21));
        Assert.Equal(0, Streak(guitar).DaysDone);
    }

    [Fact]
    public void Every_day_done_is_7_of_7_and_never_more()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14, 15, 16, 17, 18, 19, 20, 21, 22);

        Assert.Equal(7, Streak(guitar).DaysDone);
    }

    [Fact]
    public void The_days_before_an_item_was_added_are_days_not_done()
    {
        GoTo(Dec(20));
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 20, 21, 22);

        Assert.Equal(3, Streak(guitar).DaysDone);
        // No focus time this week, so the text has no time part.
        Assert.Equal("3 of 7 days", Streak(guitar).Describe());
        Assert.Equal("done 3 of the last 7 days", Streak(guitar).Say());
    }

    [Fact]
    public void The_days_Roma_was_not_opened_are_days_not_done()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14, 15);

        // Nothing is touched for four days.
        GoTo(Dec(20));

        Assert.Equal(2, Streak(guitar).DaysDone);
        Assert.DoesNotContain(_list.RoutineChecks, c => c.Day > Dec(15));
    }

    [Fact]
    public void A_day_the_item_was_removed_from_is_a_day_not_done_even_if_it_was_checked_first()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14, 15, 16);
        _list.RemoveRoutineItemFromDay(Dec(16), guitar.Id);
        GoTo(Dec(17));

        Assert.Equal(2, Streak(guitar).DaysDone);
        Assert.False(Shows(_list.GetDay(Dec(16)), guitar.Id));
        Assert.True(Item(_list.GetDay(Dec(15)), guitar.Id).IsDone);
    }

    [Fact]
    public void A_stopped_item_keeps_its_streak_on_the_days_it_was_still_on_the_list()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14, 15, 16);
        GoTo(Dec(17));
        _list.StopRepeating(Dec(17), guitar.Id);

        Assert.False(Shows(_list.GetToday(), guitar.Id));
        Assert.Equal(3, Item(_list.GetDay(Dec(16)), guitar.Id).Streak!.DaysDone);
        Assert.Equal(2, Item(_list.GetDay(Dec(15)), guitar.Id).Streak!.DaysDone);
    }

    [Fact]
    public void A_renamed_item_keeps_its_streak_and_time_and_past_days_show_the_new_name()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14, 15);
        Log(guitar, 15, 30);
        GoTo(Dec(16));

        // No rule renames an item yet, so the renamed row arrives the way sync would bring it.
        var renamed = new Checklist(
            _clock,
            _list.Sections.Select(s => s with { Name = "Day job" }),
            _list.RoutineItems.Select(i => i with { Title = "Practice guitar" }),
            _list.RoutineChecks,
            _list.OneOffItems,
            _list.TimeEntries) { FirstDayOfWeek = DayOfWeek.Monday };

        var today = Item(renamed.GetToday(), guitar.Id);
        Assert.Equal("Practice guitar", today.Title);
        Assert.Equal(new RoutineStreak(2, 30 * 60), today.Streak);
        var past = renamed.GetDay(Dec(15));
        Assert.Equal("Day job", past.Sections.Single().Name);
        Assert.Equal("Practice guitar", Item(past, guitar.Id).Title);
        Assert.True(Item(past, guitar.Id).IsDone);
        Assert.Equal(30 * 60, Item(past, guitar.Id).LoggedSeconds);
    }

    [Fact]
    public void A_check_made_before_4_AM_counts_for_the_day_before_and_the_streak_moves_on_at_4_AM()
    {
        var guitar = AddRoutine("Guitar");
        // 3:30 AM on Dec 15 is still Dec 14.
        GoTo(Dec(15), 3, 30);
        _list.SetDone(_list.Today, ItemKind.Routine, guitar.Id, true);
        Assert.Equal(Dec(14), Assert.Single(_list.RoutineChecks).Day);

        // Dec 20 is the last day whose seven days still hold Dec 14, and it lasts until 4:00 AM on Dec 21.
        GoTo(Dec(21), 3, 59);
        Assert.Equal(Dec(20), _list.Today);
        Assert.Equal(1, Streak(guitar).DaysDone);

        GoTo(Dec(21), 4, 0);
        Assert.Equal(0, Streak(guitar).DaysDone);
    }

    [Fact]
    public void One_off_items_have_no_streak()
    {
        var call = AddOneOff("Call the bank");

        Assert.Null(Item(_list.GetToday(), call.Id).Streak);
    }

    // Weekly time: focus time this week

    [Theory]
    // Today is Wednesday, December 23. The week holds Monday to Wednesday, or Sunday to Wednesday.
    [InlineData(DayOfWeek.Monday, 21, 10 + 20 + 40)]
    [InlineData(DayOfWeek.Sunday, 20, 5 + 10 + 20 + 40)]
    [InlineData(DayOfWeek.Saturday, 19, 3 + 5 + 10 + 20 + 40)]
    [InlineData(DayOfWeek.Wednesday, 23, 40)]
    [InlineData(DayOfWeek.Thursday, 17, 1 + 2 + 3 + 5 + 10 + 20 + 40)]
    public void Weekly_time_runs_from_the_first_day_of_the_week_through_today(DayOfWeek firstDay, int weekStart, int minutes)
    {
        var guitar = AddRoutine("Guitar");
        var list = new Checklist(_clock, _list.Sections, _list.RoutineItems, [], []) { FirstDayOfWeek = firstDay };
        (int Day, int Minutes)[] logged = [(16, 100), (17, 1), (18, 2), (19, 3), (20, 5), (21, 10), (22, 20), (23, 40)];
        foreach (var (day, logMinutes) in logged)
        {
            list.AddTimeEntry(Entry(ItemKind.Routine, guitar.Id, Dec(day), logMinutes * 60));
        }

        GoTo(Dec(23));

        Assert.Equal(Dec(weekStart), list.WeekStart(list.Today));
        Assert.Equal(minutes * 60, Item(list.GetToday(), guitar.Id).Streak!.WeekSeconds);
    }

    [Theory]
    [InlineData("en-US", DayOfWeek.Sunday)]
    [InlineData("en-GB", DayOfWeek.Monday)]
    public void The_week_starts_on_the_first_day_of_the_week_of_the_computers_locale(string culture, DayOfWeek firstDay)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);

            Assert.Equal(firstDay, new Checklist(_clock).FirstDayOfWeek);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Several_entries_on_a_day_add_up_and_the_time_is_written_in_hours_and_minutes()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14, 15, 16, 17, 18);
        Log(guitar, 14, 25);
        Log(guitar, 14, 25);
        Log(guitar, 16, 50);
        Log(guitar, 18, 50);
        GoTo(Dec(20));

        Assert.Equal(new RoutineStreak(5, 150 * 60), Streak(guitar));
        Assert.Equal("5 of 7 days, 2h 30m", Streak(guitar).Describe());
        Assert.Equal(50 * 60, Item(_list.GetDay(Dec(14)), guitar.Id).LoggedSeconds);
    }

    [Fact]
    public void A_new_week_starts_at_4_AM_on_its_first_day()
    {
        var guitar = AddRoutine("Guitar");
        Log(guitar, 20, 45);

        // 3:59 AM on Monday, December 21 is still Sunday, the last day of the week before.
        GoTo(Dec(21), 3, 59);
        Assert.Equal(45 * 60, Streak(guitar).WeekSeconds);

        GoTo(Dec(21), 4, 0);
        Assert.Equal(0, Streak(guitar).WeekSeconds);
    }

    [Fact]
    public void Time_counts_for_the_day_its_timer_was_started_on_whatever_the_time_stamps_say()
    {
        var guitar = AddRoutine("Guitar");
        // Started at 3:50 AM on Monday, which is still Sunday, and ended after 4:00 AM.
        var started = new DateTimeOffset(2026, 12, 21, 3, 50, 0, Minus6).UtcDateTime;
        _list.AddTimeEntry(Entry(ItemKind.Routine, guitar.Id, Dec(20), 25 * 60) with { StartedAtUtc = started, EndedAtUtc = started.AddMinutes(25) });
        GoTo(Dec(21), 9);

        Assert.Equal(25 * 60, Item(_list.GetDay(Dec(20)), guitar.Id).LoggedSeconds);
        Assert.Equal(0, Item(_list.GetDay(Dec(21)), guitar.Id).LoggedSeconds);
        Assert.Equal(0, Streak(guitar).WeekSeconds);
    }

    [Fact]
    public void An_entry_added_twice_counts_once()
    {
        var guitar = AddRoutine("Guitar");
        var entry = Entry(ItemKind.Routine, guitar.Id, Dec(14), 600);

        _list.AddTimeEntry(entry);
        _list.AddTimeEntry(entry);
        // The same id again with another length, as a phase logged again would be.
        _list.AddTimeEntry(entry with { Seconds = 900 });

        Assert.Single(_list.TimeEntries);
        Assert.Equal(900, Streak(guitar).WeekSeconds);
        Assert.Equal(900, _list.GetToday().LoggedSeconds);
    }

    [Fact]
    public void Time_is_kept_apart_by_item_and_by_kind()
    {
        var guitar = AddRoutine("Guitar");
        var stretch = AddRoutine("Stretch");
        var call = AddOneOff("Call the bank");
        Log(guitar, 14, 30);
        Log(call, 14, 10);
        // A one-off item's time under the routine item's id is not the routine item's time.
        _list.AddTimeEntry(Entry(ItemKind.OneOff, guitar.Id, Dec(14), 999));

        var today = _list.GetToday();
        Assert.Equal(30 * 60, Item(today, guitar.Id).LoggedSeconds);
        Assert.Equal(0, Item(today, stretch.Id).LoggedSeconds);
        Assert.Equal(10 * 60, Item(today, call.Id).LoggedSeconds);
        Assert.Equal(40 * 60, today.LoggedSeconds);
        Assert.Equal(0, Streak(stretch).WeekSeconds);
    }

    [Fact]
    public void Time_logged_on_a_day_the_item_was_then_removed_from_is_not_counted()
    {
        var guitar = AddRoutine("Guitar");
        Log(guitar, 14, 30);
        GoTo(Dec(15));
        Log(guitar, 15, 20);
        _list.RemoveRoutineItemFromDay(Dec(15), guitar.Id);
        GoTo(Dec(16));

        Assert.Equal(30 * 60, Streak(guitar).WeekSeconds);
        Assert.Equal(0, _list.GetDay(Dec(15)).LoggedSeconds);
        Assert.Equal(["Dec 15: 0 of 0, 0m", "Dec 14: 0 of 1, 30m"], _list.GetPastDays().Select(Line));
    }

    [Theory]
    [InlineData(0, "0m")]
    [InlineData(1, "under 1m")]
    [InlineData(59, "under 1m")]
    [InlineData(60, "1m")]
    [InlineData(119, "1m")]
    [InlineData(59 * 60, "59m")]
    [InlineData(3600, "1h")]
    [InlineData(3660, "1h 1m")]
    [InlineData(9000, "2h 30m")]
    [InlineData(100 * 3600, "100h")]
    [InlineData(-5, "0m")]
    public void Focus_time_is_written_in_hours_and_whole_minutes(int seconds, string text)
    {
        Assert.Equal(text, FocusTime.Describe(seconds));
    }

    [Theory]
    [InlineData(0, "0 minutes")]
    [InlineData(30, "under 1 minute")]
    [InlineData(60, "1 minute")]
    [InlineData(45 * 60, "45 minutes")]
    [InlineData(3600, "1 hour")]
    [InlineData(3660, "1 hour 1 minute")]
    [InlineData(9000, "2 hours 30 minutes")]
    public void Screen_readers_get_the_time_in_full_words(int seconds, string text)
    {
        Assert.Equal(text, FocusTime.Say(seconds));
        Assert.Equal(
            seconds == 0 ? "done 5 of the last 7 days" : $"done 5 of the last 7 days, {text} this week",
            new RoutineStreak(5, seconds).Say());
    }

    // Past days

    [Fact]
    public void A_list_nothing_was_ever_added_to_has_no_past_days()
    {
        GoTo(Dec(20));

        Assert.Empty(_list.GetPastDays());
    }

    [Fact]
    public void The_first_day_has_no_past_days_and_becomes_one_at_4_AM()
    {
        AddRoutine("Guitar");
        Assert.Empty(_list.GetPastDays());

        GoTo(Dec(15), 3, 59);
        Assert.Empty(_list.GetPastDays());

        GoTo(Dec(15), 4, 0);
        Assert.Equal(["Dec 14: 0 of 1, 0m"], _list.GetPastDays().Select(Line));
    }

    [Fact]
    public void Past_days_are_listed_newest_first_with_what_was_done_and_the_time_logged()
    {
        var guitar = AddRoutine("Guitar");
        var stretch = AddRoutine("Stretch");
        var call = AddOneOff("Call the bank");
        CheckOn(guitar, 14, 15);
        CheckOn(stretch, 15);
        _list.SetDone(Dec(15), ItemKind.OneOff, call.Id, true);
        Log(guitar, 14, 30);
        Log(guitar, 15, 25);
        Log(call, 15, 5);
        // Roma is not opened on Dec 16 and 17.
        GoTo(Dec(18));

        Assert.Equal(
            ["Dec 17: 0 of 2, 0m", "Dec 16: 0 of 2, 0m", "Dec 15: 3 of 3, 30m", "Dec 14: 1 of 3, 30m"],
            _list.GetPastDays().Select(Line));
    }

    [Fact]
    public void A_past_day_shows_each_items_check_state_and_logged_time_and_cannot_be_changed()
    {
        var guitar = AddRoutine("Guitar");
        var stretch = AddRoutine("Stretch");
        CheckOn(guitar, 14);
        Log(guitar, 14, 30);
        GoTo(Dec(15));

        var past = _list.GetDay(Dec(14));

        Assert.True(past.IsReadOnly);
        Assert.Equal((true, 30 * 60), (Item(past, guitar.Id).IsDone, Item(past, guitar.Id).LoggedSeconds));
        Assert.Equal((false, 0), (Item(past, stretch.Id).IsDone, Item(past, stretch.Id).LoggedSeconds));
        Assert.Throws<DayIsReadOnlyException>(() => _list.SetDone(Dec(14), ItemKind.Routine, stretch.Id, true));
        // Today starts fresh.
        Assert.False(Item(_list.GetToday(), guitar.Id).IsDone);
        Assert.Equal(0, Item(_list.GetToday(), guitar.Id).LoggedSeconds);
    }

    [Fact]
    public void A_carried_one_off_item_shows_open_on_the_days_it_was_carried_and_done_on_the_day_it_was_checked()
    {
        var call = AddOneOff("Call the bank");
        Log(call, 14, 10);
        Log(call, 16, 20);
        GoTo(Dec(16));
        _list.SetDone(Dec(16), ItemKind.OneOff, call.Id, true);
        GoTo(Dec(18));

        Assert.Equal((false, 0, 600), Carried(Dec(14)));
        Assert.Equal((false, 1, 0), Carried(Dec(15)));
        Assert.Equal((true, 2, 1200), Carried(Dec(16)));
        Assert.False(Shows(_list.GetDay(Dec(17)), call.Id));
        Assert.Equal(
            ["Dec 17: 0 of 0, 0m", "Dec 16: 1 of 1, 20m", "Dec 15: 0 of 1, 0m", "Dec 14: 0 of 1, 10m"],
            _list.GetPastDays().Select(Line));

        (bool Done, int CarriedDays, int Seconds) Carried(DateOnly day)
        {
            var item = Item(_list.GetDay(day), call.Id);
            return (item.IsDone, item.CarriedDays, item.LoggedSeconds);
        }
    }

    [Fact]
    public void A_deleted_one_off_item_is_gone_from_the_past_days_too()
    {
        AddRoutine("Guitar");
        var call = AddOneOff("Call the bank");
        Log(call, 14, 10);
        GoTo(Dec(15));
        _list.DeleteOneOffItem(Dec(15), call.Id);
        GoTo(Dec(16));

        Assert.Equal(["Dec 15: 0 of 1, 0m", "Dec 14: 0 of 1, 0m"], _list.GetPastDays().Select(Line));
    }

    [Fact]
    public void Items_added_stopped_or_removed_from_one_day_show_only_on_the_days_they_were_on_the_list()
    {
        var guitar = AddRoutine("Guitar");
        var stretch = AddRoutine("Stretch");
        GoTo(Dec(15));
        _list.RemoveRoutineItemFromDay(Dec(15), guitar.Id);
        GoTo(Dec(16));
        _list.StopRepeating(Dec(16), stretch.Id);
        var read = AddRoutine("Read");
        GoTo(Dec(17));

        Assert.Equal(["Guitar", "Stretch"], Titles(Dec(14)));
        Assert.Equal(["Stretch"], Titles(Dec(15)));
        Assert.Equal(["Guitar", "Read"], Titles(Dec(16)));
        Assert.Equal(["Guitar", "Read"], Titles(Dec(17)));
        Assert.False(Shows(_list.GetDay(Dec(15)), read.Id));

        string[] Titles(DateOnly day) => [.. _list.GetDay(day).Sections.SelectMany(s => s.Items).Select(i => i.Title)];
    }

    [Fact]
    public void An_item_that_was_stopped_on_the_day_it_was_added_leaves_no_past_days()
    {
        var guitar = AddRoutine("Guitar");
        _list.StopRepeating(Dec(14), guitar.Id);
        GoTo(Dec(16));

        Assert.Empty(_list.GetPastDays());
    }

    // Clock changes

    [Fact]
    public void When_the_clock_is_set_back_the_days_from_today_on_are_not_past_days_and_do_not_count()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14, 15, 16, 17, 18);
        Log(guitar, 18, 30);

        // The computer's clock is set back three days.
        GoTo(Dec(15));

        Assert.Equal(["Dec 14: 1 of 1, 0m"], _list.GetPastDays().Select(Line));
        Assert.Equal(new RoutineStreak(2, 0), Streak(guitar));

        // And back to before anything was added.
        GoTo(Dec(10));
        Assert.Empty(_list.GetPastDays());
        Assert.Empty(_list.GetToday().Sections.SelectMany(s => s.Items));

        // Set right again, nothing was lost.
        GoTo(Dec(19));
        Assert.Equal(new RoutineStreak(5, 30 * 60), Streak(guitar));
        Assert.Equal(5, _list.GetPastDays().Count);
    }

    [Fact]
    public void A_change_of_time_zone_moves_today_but_not_the_days_things_were_done_on()
    {
        var guitar = AddRoutine("Guitar");
        CheckOn(guitar, 14, 15);
        Log(guitar, 15, 30);
        // 9:00 PM on Dec 15 in UTC-6 is 12:00 noon on Dec 16 in UTC+9.
        GoTo(Dec(15), 21);
        var plus9 = TimeZoneInfo.CreateCustomTimeZone("Test+0900", TimeSpan.FromHours(9), "Test+0900", "Test+0900");
        var travelled = new Checklist(
            new TestClock(_clock.Now, plus9), _list.Sections, _list.RoutineItems, _list.RoutineChecks, _list.OneOffItems, _list.TimeEntries)
        {
            FirstDayOfWeek = DayOfWeek.Monday,
        };

        Assert.Equal(Dec(15), _list.Today);
        Assert.Equal(Dec(16), travelled.Today);
        Assert.Equal(["Dec 15: 1 of 1, 30m", "Dec 14: 1 of 1, 0m"], travelled.GetPastDays().Select(Line));
        Assert.Equal(new RoutineStreak(2, 30 * 60), Item(travelled.GetToday(), guitar.Id).Streak);
    }

    [Fact]
    public void A_day_made_shorter_or_longer_by_a_clock_change_is_still_one_day()
    {
        // In this zone clocks jump from 04:00 to 05:00 on March 8 and go back from 04:30 to 03:30 on November 1.
        var clock = new TestClock(new DateTimeOffset(2026, 3, 5, 9, 0, 0, TimeSpan.FromHours(-3)), DstAt4Zone());
        var list = new Checklist(clock) { FirstDayOfWeek = DayOfWeek.Monday };
        var guitar = list.AddRoutineItem(list.Today, list.AddSection("Home").Id, "Guitar");
        for (var i = 0; i < 6; i++)
        {
            list.SetDone(list.Today, ItemKind.Routine, guitar.Id, true);
            list.AddTimeEntry(Entry(ItemKind.Routine, guitar.Id, list.Today, 600));
            // A day is 23 hours long across the change, so step from one day's start to the next.
            clock.Now = list.Clock.NextDayStart().AddHours(5);
        }

        Assert.Equal(new DateOnly(2026, 3, 11), list.Today);
        Assert.Equal(
            [new DateOnly(2026, 3, 10), new(2026, 3, 9), new(2026, 3, 8), new(2026, 3, 7), new(2026, 3, 6), new(2026, 3, 5)],
            list.GetPastDays().Select(d => d.Day));
        Assert.All(list.GetPastDays(), day => Assert.Equal((1, 600), (day.DoneCount, day.LoggedSeconds)));
        // Monday, March 9 and Tuesday, March 10 are this week.
        Assert.Equal(new RoutineStreak(6, 1200), Item(list.GetToday(), guitar.Id).Streak);

        // The hour that happens twice on November 1 does not start a day twice.
        clock.Now = new DateTimeOffset(2026, 11, 1, 4, 10, 0, TimeSpan.FromHours(-2));
        Assert.Equal(new DateOnly(2026, 11, 1), list.Today);
        var pastDays = list.GetPastDays().Count;
        clock.Advance(TimeSpan.FromMinutes(40));
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 3, 50, 0, TimeSpan.FromHours(-3)), TimeZoneInfo.ConvertTime(clock.GetUtcNow(), clock.LocalTimeZone));
        Assert.Equal(new DateOnly(2026, 11, 1), list.Today);
        Assert.Equal(pastDays, list.GetPastDays().Count);
    }

    // A year of data

    [Fact]
    public void A_year_of_data_stays_quick()
    {
        var clock = TestClock.At(2025, 12, 23);
        var list = new Checklist(clock) { FirstDayOfWeek = DayOfWeek.Monday };
        var sections = new[] { "Personal", "Work", "Study", "Home" }.Select(list.AddSection).ToList();
        var routine = Enumerable.Range(0, 12).Select(i => list.AddRoutineItem(list.Today, sections[i % 4].Id, $"Routine {i}")).ToList();
        for (var day = 0; day < 365; day++)
        {
            var today = list.Today;
            foreach (var item in routine.Where((_, i) => (day + i) % 4 != 0))
            {
                list.SetDone(today, ItemKind.Routine, item.Id, true);
                list.AddTimeEntry(Entry(ItemKind.Routine, item.Id, today, 1500));
                list.AddTimeEntry(Entry(ItemKind.Routine, item.Id, today, 1500));
            }

            for (var i = 0; i < 3; i++)
            {
                var oneOff = list.AddOneOffItem(today, sections[i].Id, $"One-off {day}/{i}");
                // The first is done on its own day. The others are carried and done the day after,
                // except those of every tenth day, which are never done and stay on the list.
                if (i == 0)
                {
                    list.SetDone(today, ItemKind.OneOff, oneOff.Id, true);
                }
            }

            clock.Advance(TimeSpan.FromDays(1));
            foreach (var carried in list.GetToday().Sections.SelectMany(s => s.Items).Where(i => i.CarriedDays == 1 && day % 10 != 0).ToList())
            {
                list.SetDone(list.Today, ItemKind.OneOff, carried.Id, true);
            }
        }

        Assert.Equal(new DateOnly(2026, 12, 23), list.Today);
        Assert.True(list.TimeEntries.Count > 6000);
        Assert.True(list.RoutineChecks.Count > 3000);
        Assert.Equal(365 * 3, list.OneOffItems.Count);

        // Run once first, so the time measured is not the time to compile the methods.
        list.GetToday();
        list.GetPastDays();
        var watch = Stopwatch.StartNew();
        var newest = list.GetToday();
        var past = list.GetPastDays();
        var oldest = list.GetDay(past[^1].Day);
        watch.Stop();

        Assert.Equal(365, past.Count);
        Assert.Equal(new DateOnly(2025, 12, 23), oldest.Day);
        Assert.Equal(12 + 3, oldest.TotalCount);
        Assert.All(past, day => Assert.InRange(day.TotalCount, 12, 100));
        Assert.Equal(12, newest.Sections.SelectMany(s => s.Items).Count(i => i.Streak is not null));
        // Around 50 ms on a laptop. The limit is far above that so a busy build machine does not fail it,
        // and far below what reading every row for every day would take as the data grows.
        Assert.True(watch.ElapsedMilliseconds < 1500, $"Today, the past days and one past day took {watch.ElapsedMilliseconds} ms.");
    }

    private static TimeZoneInfo DstAt4Zone()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 4, 0, 0), 3, 8);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 4, 30, 0), 11, 1);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1), start, end);
        return TimeZoneInfo.CreateCustomTimeZone("Test-4AM-DST", TimeSpan.FromHours(-3), "Test", "Test", "Test DST", [rule]);
    }
}
