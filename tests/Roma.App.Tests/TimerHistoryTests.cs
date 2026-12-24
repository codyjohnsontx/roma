using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.App.Tests;

/// <summary>
/// The time a timer logs, as the streak line and the past days show it while the app stays open:
/// counted as soon as the timer stops or finishes, and for the day the timer was started on.
/// </summary>
public sealed class TimerHistoryTests : PastDaysTest
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private static void StartTimer(Screen screen, string item)
    {
        screen.Click($"Timer for {item}");
        screen.Click($"Start the timer for {item}");
    }

    [AvaloniaFact]
    public void Stopping_a_timer_adds_its_time_to_this_weeks_time_at_once()
    {
        SeedNineDays();
        var screen = Start();
        Assert.Equal("5 of 7 days, 2h 30m", screen.Streak("Practice guitar"));
        StartTimer(screen, "Practice guitar");
        Pass(screen, TimeSpan.FromMinutes(10));
        // Nothing is counted while the timer runs.
        Assert.Equal("5 of 7 days, 2h 30m", screen.Streak("Practice guitar"));

        screen.Click("Stop the timer");

        Assert.Null(screen.TimerBar);
        Assert.Equal("5 of 7 days, 2h 40m", screen.Streak("Practice guitar"));
        Assert.Equal("[ ] Practice guitar | every day | 30 min", screen.Items("Personal")[0]);
        // The screen shows what a fresh start reads from the database.
        Assert.Equal("5 of 7 days, 2h 40m", Start().Streak("Practice guitar"));
    }

    [AvaloniaFact]
    public void Finishing_a_timer_adds_its_time_and_the_day_done_at_once()
    {
        SeedNineDays();
        var screen = Start();
        Assert.Equal("1 of 7 days", screen.Streak("Stretch"));
        StartTimer(screen, "Stretch");

        Pass(screen, TimeSpan.FromMinutes(25) - Second);
        Assert.Equal("1 of 7 days", screen.Streak("Stretch"));
        Pass(screen, Second);

        Assert.Null(screen.TimerBar);
        Assert.Equal("[x] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal("2 of 7 days, 25m", screen.Streak("Stretch"));
        Assert.Equal("2 of 7 days, 25m", Start().Streak("Stretch"));
    }

    [AvaloniaFact]
    public void The_streak_line_says_the_new_time_to_screen_readers()
    {
        SeedNineDays();
        var screen = Start();
        StartTimer(screen, "Stretch");
        Pass(screen, TimeSpan.FromMinutes(25));

        Assert.Equal("every day, done 2 of the last 7 days, 25 minutes this week", screen.CheckBox("Stretch").GetValue(AutomationProperties.HelpTextProperty));
    }

    [AvaloniaFact]
    public void Each_focus_round_is_added_as_it_ends()
    {
        SeedNineDays();
        Seed(list => list.SetTimerSetup(Dec22, ItemKind.Routine, list.RoutineItems.Single(i => i.Title == "Stretch").Id, TimerSetup.FocusRounds(20, 5, 2)));
        var screen = Start();
        StartTimer(screen, "Stretch");

        Pass(screen, TimeSpan.FromMinutes(20));
        Assert.Equal("1 of 7 days, 20m", screen.Streak("Stretch"));
        // The break adds nothing.
        Pass(screen, TimeSpan.FromMinutes(5));
        Assert.Equal("1 of 7 days, 20m", screen.Streak("Stretch"));
        Pass(screen, TimeSpan.FromMinutes(20));
        Assert.Equal("2 of 7 days, 40m", screen.Streak("Stretch"));
    }

    [AvaloniaFact]
    public void Todays_logged_time_shows_on_the_day_once_it_is_a_past_day_without_a_restart()
    {
        SeedNineDays();
        var screen = Start();
        StartTimer(screen, "Write release notes");
        Pass(screen, TimeSpan.FromMinutes(15));
        screen.Click("Stop the timer");
        StartTimer(screen, "Practice guitar");
        Pass(screen, TimeSpan.FromMinutes(30));

        GoTo(Dec(23), 4);
        screen.Settle();
        screen.Click("Past days");

        // An hour was logged for the guitar before the app started. The timers added 30 and 15 minutes.
        Assert.Equal("Tuesday, December 22 | 1 of 4 done \u00b7 1h 45m logged", screen.PastDays[0]);
        screen.OpenPastDay("Tuesday, December 22");
        Assert.Equal(["[x] Practice guitar | every day | 1h 30m", "[ ] Stretch | every day"], screen.Items("Personal"));
        Assert.Equal(["[ ] Inbox to zero | every day", "[ ] Write release notes | carried 1 day | 15m"], screen.Items("Work"));
    }

    [AvaloniaFact]
    public void A_timer_that_runs_past_4_AM_counts_for_the_day_it_was_started_on()
    {
        SeedNineDays();
        GoTo(Dec(23), 3, 45);
        var screen = Start();
        Assert.Equal("Tuesday, December 22", screen.Date);
        StartTimer(screen, "Practice guitar");

        Pass(screen, TimeSpan.FromMinutes(20));

        // The new day has started and the timer goes on. December 16, a day done, is no longer among the last seven days.
        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Equal("Practice guitar | Countdown | 10:00", screen.TimerBar);
        Assert.Equal("4 of 7 days, 2h 30m", screen.Streak("Practice guitar"));

        Pass(screen, TimeSpan.FromMinutes(10));

        // The finish checks Tuesday, the day the timer was started on, and its 30 minutes are in this week.
        Assert.Null(screen.TimerBar);
        Assert.Equal("[ ] Practice guitar | every day | 30 min", screen.Items("Personal")[0]);
        Assert.Equal("5 of 7 days, 3h", screen.Streak("Practice guitar"));
        screen.Click("Past days");
        Assert.Equal("Tuesday, December 22 | 1 of 4 done \u00b7 1h 30m logged", screen.PastDays[0]);
        Assert.Equal("5 of 7 days, 3h", Start().Streak("Practice guitar"));
    }

    [AvaloniaFact]
    public void A_timer_stopped_after_4_AM_counts_for_the_day_it_was_started_on()
    {
        SeedNineDays();
        GoTo(Dec(23), 3, 45);
        var screen = Start();
        StartTimer(screen, "Practice guitar");
        Pass(screen, TimeSpan.FromMinutes(20));

        screen.Click("Stop the timer");

        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Equal("4 of 7 days, 2h 50m", screen.Streak("Practice guitar"));
        screen.Click("Past days");
        Assert.Equal("Tuesday, December 22 | 0 of 4 done \u00b7 1h 20m logged", screen.PastDays[0]);
    }

    [AvaloniaFact]
    public void The_bar_stays_while_the_past_days_are_open_and_the_open_days_show_its_time_when_it_finishes()
    {
        SeedNineDays();
        GoTo(Dec(23), 3, 45);
        var screen = Start();
        StartTimer(screen, "Practice guitar");
        screen.Click("Past days");
        Assert.Equal(8, screen.PastDays.Count);
        Assert.Equal("Practice guitar | Countdown | 30:00", screen.TimerBar);

        Pass(screen, TimeSpan.FromMinutes(20));
        Assert.Equal("Practice guitar | Countdown | 10:00", screen.TimerBar);
        Assert.Equal("Tuesday, December 22 | 0 of 4 done \u00b7 1h logged", screen.PastDays[0]);
        Pass(screen, TimeSpan.FromMinutes(10));

        Assert.Null(screen.TimerBar);
        Assert.Equal(9, screen.PastDays.Count);
        Assert.Equal("Tuesday, December 22 | 1 of 4 done \u00b7 1h 30m logged", screen.PastDays[0]);
        Assert.Equal(TimerRunState.Finished, SavedTimers().Single().State);
        screen.OpenPastDay("Tuesday, December 22");
        Assert.Equal("[x] Practice guitar | every day | 1h 30m", screen.Items("Personal")[0]);
        screen.Click("Back to past days");
        screen.Click("Back to today");
        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Equal("5 of 7 days, 3h", screen.Streak("Practice guitar"));
    }

    [AvaloniaFact]
    public void Pause_Resume_and_Stop_work_from_the_past_days()
    {
        SeedNineDays();
        var screen = Start();
        StartTimer(screen, "Practice guitar");
        screen.Click("Past days");
        Pass(screen, TimeSpan.FromMinutes(10));

        screen.Click("Pause the timer");
        Pass(screen, TimeSpan.FromMinutes(5));
        Assert.Equal("Practice guitar | Countdown, paused | 20:00", screen.TimerBar);
        Assert.Equal(TimerRunState.Paused, SavedTimers().Single().State);

        screen.OpenPastDay("Monday, December 21");
        screen.Click("Resume the timer");
        Pass(screen, TimeSpan.FromMinutes(1));
        Assert.Equal("Practice guitar | Countdown | 19:00", screen.TimerBar);
        screen.Click("Stop the timer");

        Assert.Null(screen.TimerBar);
        Assert.Contains("Practice guitar: 660", SavedTime());
        Assert.Equal("Monday, December 21", screen.PastDate);
        Assert.Equal("Back to past days", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Stopping_the_timer_from_the_past_days_with_the_keyboard_goes_back_to_the_day_that_had_the_focus()
    {
        SeedNineDays();
        var screen = Start();
        StartTimer(screen, "Practice guitar");
        screen.Click("Past days");
        screen.Press(PhysicalKey.ArrowDown);
        var sunday = screen.DayButton("Sunday, December 20");
        Assert.Same(sunday, screen.Focused);
        screen.Button("Stop the timer").Focus();

        screen.Press(PhysicalKey.Enter);

        Assert.Null(screen.TimerBar);
        Assert.Same(sunday, screen.Focused);
        Assert.True(screen.HasFocusOutline);
        screen.Press(PhysicalKey.Escape);
        Assert.Equal("Tuesday, December 22", screen.Date);
    }

    [AvaloniaFact]
    public void Escape_goes_back_from_the_past_days_after_the_timer_was_paused_with_the_keyboard()
    {
        SeedNineDays();
        var screen = Start();
        StartTimer(screen, "Practice guitar");
        screen.Click("Past days");
        screen.OpenPastDay("Sunday, December 20");
        screen.Button("Pause the timer").Focus();
        screen.Press(PhysicalKey.Space);
        Assert.Equal("Practice guitar | Countdown, paused | 30:00", screen.TimerBar);
        Assert.Equal("Resume the timer", screen.FocusedName);
        Assert.Equal("Sunday, December 20", screen.PastDate);

        screen.Press(PhysicalKey.Escape);
        Assert.Same(screen.DayButton("Sunday, December 20"), screen.Focused);

        screen.Button("Resume the timer").Focus();
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Practice guitar | Countdown | 30:00", screen.TimerBar);
        Assert.Equal(8, screen.PastDays.Count);
        screen.Press(PhysicalKey.Escape);
        Assert.Equal("Tuesday, December 22", screen.Date);
        Assert.Equal("Past days", screen.FocusedName);

        // Over today's list the bar has no use for Escape.
        screen.Button("Pause the timer").Focus();
        screen.Press(PhysicalKey.Escape);
        Assert.Equal("Tuesday, December 22", screen.Date);
        Assert.Equal("Pause the timer", screen.FocusedName);
        Assert.Equal("Practice guitar | Countdown | 30:00", screen.TimerBar);
    }

    [AvaloniaFact]
    public void The_past_days_scroll_with_the_keyboard_in_the_bar()
    {
        SeedNineDays();
        var screen = Start(width: 360, height: 400);
        StartTimer(screen, "Practice guitar");
        screen.Click("Past days");
        var scroller = screen.DayButton("Monday, December 21").FindAncestorOfType<ScrollViewer>()!;
        screen.Button("Pause the timer").Focus();

        screen.Press(PhysicalKey.End);
        Assert.Equal(scroller.Extent.Height - scroller.Viewport.Height, scroller.Offset.Y, 1.0);
        var end = scroller.Offset.Y;
        Assert.True(end > 0, "The days do not scroll.");
        screen.Press(PhysicalKey.PageUp);
        Assert.True(scroller.Offset.Y < end, "Page Up did not scroll.");
        screen.Press(PhysicalKey.Home);
        Assert.Equal(0, scroller.Offset.Y);
        screen.Press(PhysicalKey.ArrowDown);
        Assert.True(scroller.Offset.Y > 0, "The down arrow did not scroll.");
        screen.Press(PhysicalKey.ArrowUp);
        Assert.Equal(0, scroller.Offset.Y);
        screen.Press(PhysicalKey.PageDown);
        Assert.True(scroller.Offset.Y > 0, "Page Down did not scroll.");
        Assert.Equal("Pause the timer", screen.FocusedName);
    }

    [AvaloniaFact]
    public void The_keyboard_stays_in_the_bar_when_the_past_days_are_read_again_and_leaves_it_when_the_timer_finishes()
    {
        SeedNineDays();
        GoTo(Dec(23), 3, 45);
        var screen = Start();
        StartTimer(screen, "Practice guitar");
        screen.Click("Past days");
        screen.DayButton("Sunday, December 20").Focus();
        screen.Button("Stop the timer").Focus();

        Pass(screen, TimeSpan.FromMinutes(20));
        Assert.Equal(9, screen.PastDays.Count);
        Assert.Equal("Stop the timer", screen.FocusedName);

        Pass(screen, TimeSpan.FromMinutes(10));
        Assert.Null(screen.TimerBar);
        Assert.Same(screen.DayButton("Sunday, December 20"), screen.Focused);
    }

    [AvaloniaFact]
    public void A_timer_of_today_that_finishes_while_the_past_days_are_open_leaves_their_rows_alone()
    {
        SeedNineDays();
        var screen = Start();
        StartTimer(screen, "Practice guitar");
        screen.Click("Past days");
        var monday = screen.DayButton("Monday, December 21");
        monday.Focus();

        Pass(screen, TimeSpan.FromMinutes(30));

        // Today is not a past day, so nothing here changed and the row that has the focus is still the same one.
        Assert.Contains("Practice guitar: 1800 (finished)", SavedTime());
        Assert.Same(monday, screen.DayButton("Monday, December 21"));
        Assert.Same(monday, screen.Focused);
        screen.Click("Back to today");
        Assert.Equal("[x] Practice guitar | every day | 30 min", screen.Items("Personal")[0]);
        Assert.Equal("6 of 7 days, 3h", screen.Streak("Practice guitar"));
    }

    [AvaloniaFact]
    public void An_open_past_day_shows_the_time_of_a_timer_that_finishes_for_it()
    {
        SeedNineDays();
        GoTo(Dec(23), 3, 45);
        var screen = Start();
        StartTimer(screen, "Practice guitar");
        Pass(screen, TimeSpan.FromMinutes(20));
        screen.Click("Past days");
        screen.OpenPastDay("Tuesday, December 22");
        Assert.Equal("[ ] Practice guitar | every day | 1h", screen.Items("Personal")[0]);

        Pass(screen, TimeSpan.FromMinutes(10));

        Assert.Equal("Tuesday, December 22", screen.PastDate);
        Assert.Equal("1 of 4 done \u00b7 1h 30m logged", screen.PastProgress);
        Assert.Equal("[x] Practice guitar | every day | 1h 30m", screen.Items("Personal")[0]);
    }

    [AvaloniaFact]
    public void A_running_timer_is_still_in_the_bar_with_the_right_time_after_a_look_at_the_past_days()
    {
        SeedNineDays();
        var screen = Start();
        StartTimer(screen, "Practice guitar");

        screen.Click("Past days");
        Pass(screen, TimeSpan.FromMinutes(12));
        screen.Click("Back to today");

        Assert.Equal("Practice guitar | Countdown | 18:00", screen.TimerBar);
        Pass(screen, Second);
        Assert.Equal("Practice guitar | Countdown | 17:59", screen.TimerBar);
    }

    [AvaloniaFact]
    public void Time_that_could_not_be_saved_is_not_counted_and_is_counted_once_when_it_is_saved()
    {
        SeedNineDays();
        var screen = Start();
        StartTimer(screen, "Practice guitar");
        Pass(screen, TimeSpan.FromMinutes(10));
        RefuseNewTime();

        screen.Click("Stop the timer");

        // The list is read again as it was saved, where the timer is still running and its ten minutes are not logged.
        Assert.StartsWith("Roma could not save the timer, so the list and the timer are shown as they were last saved.", screen.SaveError);
        Assert.Equal("Practice guitar | Countdown | 20:00", screen.TimerBar);
        Assert.Equal("5 of 7 days, 2h 30m", screen.Streak("Practice guitar"));

        AllowNewTime();
        Pass(screen, TimeSpan.FromMinutes(5));
        screen.Click("Stop the timer");

        Assert.Null(screen.SaveError);
        Assert.Equal("5 of 7 days, 2h 45m", screen.Streak("Practice guitar"));
        Assert.Equal("5 of 7 days, 2h 45m", Start().Streak("Practice guitar"));
    }

    [AvaloniaFact]
    public void The_past_days_show_what_is_saved_after_a_timer_save_failed_while_they_were_open()
    {
        SeedNineDays();
        GoTo(Dec(23), 3, 45);
        var screen = Start();
        StartTimer(screen, "Practice guitar");
        Pass(screen, TimeSpan.FromMinutes(20));
        screen.Click("Past days");
        RefuseNewTime();

        Pass(screen, TimeSpan.FromMinutes(10));

        Assert.StartsWith("Roma could not save the timer, so the list and the timer are shown as they were last saved.", screen.SaveError);
        // The finish was not saved, so Tuesday is not checked and has no more time.
        Assert.Equal("Tuesday, December 22 | 0 of 4 done \u00b7 1h logged", screen.PastDays[0]);

        AllowNewTime();
        Pass(screen, Second);

        Assert.Null(screen.SaveError);
        Assert.Equal("Tuesday, December 22 | 1 of 4 done \u00b7 1h 30m logged", screen.PastDays[0]);
    }

    [AvaloniaFact]
    public void Opening_the_past_days_closes_the_timer_picker()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Timer for Stretch");
        Assert.NotNull(screen.PickerTitle);

        // Tab stays inside the picker, but a screen reader can still press a button behind it.
        screen.Button("Past days").Focus();
        screen.Press(PhysicalKey.Enter);

        Assert.Null(screen.PickerTitle);
        Assert.Equal(8, screen.PastDays.Count);
        screen.Click("Back to today");
        Assert.Null(screen.PickerTitle);
        Assert.Equal("Past days", screen.FocusedName);
    }
}
