using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Roma.App.Timers;
using Roma.Core.Days;
using Roma.Core.Timers;
using Roma.Storage;
using Xunit;

namespace Roma.App.Tests;

/// <summary>The timer bar, used through the window with a clock the test moves: counting down, pause, stop, finish and restart.</summary>
public sealed class TimerBarTests : ScreenTest
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private void SeedDay() => Seed(list =>
    {
        var personal = list.AddSection("Personal").Id;
        list.AddRoutineItem(Dec22, personal, "Practice guitar", TimerSetup.Countdown(30));
        list.AddRoutineItem(Dec22, personal, "Stretch");
        list.AddOneOffItem(Dec22, personal, "Call the bank");
        list.AddRoutineItem(Dec22, list.AddSection("Study").Id, "Study C# async", TimerSetup.FocusRounds(50, 10, 2));
    });

    /// <summary>Starts the app and the timer of an item, with the setup the picker opens with.</summary>
    private Screen StartTimer(string item)
    {
        SeedDay();
        var screen = Start();
        StartTimer(screen, item);
        return screen;
    }

    private static void StartTimer(Screen screen, string item)
    {
        screen.Click($"Timer for {item}");
        screen.Click($"Start the timer for {item}");
    }

    [AvaloniaFact]
    public void There_is_no_bar_until_a_timer_runs()
    {
        SeedDay();
        var screen = Start();

        Assert.Null(screen.TimerBar);
        Assert.False(screen.Has<Button>("Pause the timer"));
        Assert.False(screen.Has<Button>("Stop the timer"));
    }

    [AvaloniaFact]
    public void The_time_left_counts_down_each_second_and_the_tick_writes_nothing()
    {
        var screen = StartTimer("Stretch");
        var started = SavedTimers().Single();
        Sql("CREATE TABLE Writes (N INTEGER)");
        foreach (var table in new[] { "TimerRun", "TimeEntry", "RoutineItem", "RoutineCheck", "OneOffItem", "Section" })
        {
            Sql($"CREATE TRIGGER {table}Insert AFTER INSERT ON {table} BEGIN INSERT INTO Writes VALUES (1); END");
            Sql($"CREATE TRIGGER {table}Update AFTER UPDATE ON {table} BEGIN INSERT INTO Writes VALUES (1); END");
        }

        Pass(screen, Second);
        Assert.Equal("Stretch | Countdown | 24:59", screen.TimerBar);
        Pass(screen, Second);
        Assert.Equal("Stretch | Countdown | 24:58", screen.TimerBar);
        for (var i = 0; i < 58; i++)
        {
            Pass(screen, Second);
        }

        Assert.Equal("Stretch | Countdown | 24:00", screen.TimerBar);
        Assert.Equal(started, SavedTimers().Single());
        Assert.Equal(0L, Count("Writes"));
    }

    [AvaloniaFact]
    public void The_time_left_comes_from_the_stored_end_time_however_late_or_far_apart_the_ticks_are()
    {
        var screen = StartTimer("Stretch");

        Pass(screen, TimeSpan.FromSeconds(0.4));
        Assert.Equal("Stretch | Countdown | 25:00", screen.TimerBar);
        Pass(screen, TimeSpan.FromSeconds(0.7));
        Assert.Equal("Stretch | Countdown | 24:59", screen.TimerBar);
        // A tick that is late by minutes, as after the computer slept.
        Pass(screen, TimeSpan.FromMinutes(7.5));
        Assert.Equal("Stretch | Countdown | 17:29", screen.TimerBar);
        Pass(screen, TimeSpan.FromSeconds(0.9));
        Assert.Equal("Stretch | Countdown | 17:28", screen.TimerBar);
    }

    [AvaloniaFact]
    public void Pause_holds_the_time_left_and_Resume_goes_on_from_it()
    {
        var screen = StartTimer("Stretch");
        Pass(screen, TimeSpan.FromMinutes(1));

        screen.Click("Pause the timer");

        Assert.Equal("Stretch | Countdown, paused | 24:00", screen.TimerBar);
        Assert.True(screen.Has<Button>("Resume the timer"));
        Assert.False(screen.Has<Button>("Pause the timer"));
        Assert.Equal(TimerRunState.Paused, SavedTimers().Single().State);

        Pass(screen, TimeSpan.FromMinutes(10));
        Assert.Equal("Stretch | Countdown, paused | 24:00", screen.TimerBar);

        screen.Click("Resume the timer");
        Assert.Equal("Stretch | Countdown | 24:00", screen.TimerBar);
        Assert.Equal(TimerRunState.Running, SavedTimers().Single().State);
        Assert.Equal(600, SavedTimers().Single().PausedTotalSeconds);
        Pass(screen, Second);
        Assert.Equal("Stretch | Countdown | 23:59", screen.TimerBar);

        Pass(screen, TimeSpan.FromMinutes(24));
        Assert.Null(screen.TimerBar);
        Assert.Equal(["Stretch: 1500 (finished)"], SavedTime());
    }

    [AvaloniaFact]
    public void Stop_takes_the_bar_away_logs_the_time_so_far_and_leaves_the_item_unchecked()
    {
        var screen = StartTimer("Stretch");
        Pass(screen, TimeSpan.FromMinutes(5));

        screen.Click("Stop the timer");

        Assert.Null(screen.TimerBar);
        Assert.Equal("[ ] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal(TimerRunState.Stopped, SavedTimers().Single().State);
        Assert.Equal(["Stretch: 300"], SavedTime());
        Assert.Equal("[ ] Stretch (every day)", SavedItems("Personal")[1]);
        // The bar is gone, so the keyboard moves to the item that was timed.
        Assert.Equal("Timer for Stretch", screen.FocusedName);

        // Nothing more happens when the timer's end time comes.
        Pass(screen, TimeSpan.FromMinutes(30));
        Assert.Equal("[ ] Stretch | every day", screen.Items("Personal")[1]);
    }

    [AvaloniaFact]
    public void Finishing_the_timer_checks_the_item_off_on_the_screen_and_in_the_database()
    {
        var screen = StartTimer("Stretch");
        Assert.Equal("0 of 4 done", screen.Progress);

        Pass(screen, TimeSpan.FromMinutes(25) - Second);
        Assert.Equal("Stretch | Countdown | 00:01", screen.TimerBar);
        Assert.Equal("[ ] Stretch | every day", screen.Items("Personal")[1]);
        Pass(screen, Second);

        Assert.Null(screen.TimerBar);
        Assert.Equal("[x] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal("1 of 4 done", screen.Progress);
        Assert.Equal(["Personal 1/3", "Study 0/1"], screen.Sections);
        Assert.Equal("[x] Stretch (every day)", SavedItems("Personal")[1]);
        Assert.Equal(TimerRunState.Finished, SavedTimers().Single().State);
        Assert.Equal(["Stretch: 1500 (finished)"], SavedTime());
    }

    [AvaloniaFact]
    public void Rounds_show_each_focus_and_break_and_check_the_item_after_the_last_round()
    {
        var screen = StartTimer("Study C# async");
        Assert.Equal("Study C# async | Round 1 of 2, focus | 50:00", screen.TimerBar);

        Pass(screen, TimeSpan.FromMinutes(50));
        Assert.Equal("Study C# async | Round 1 of 2, break | 10:00", screen.TimerBar);
        Assert.Equal("[ ] Study C# async | every day | 2 x 50/10", screen.Items("Study")[0]);
        Pass(screen, TimeSpan.FromMinutes(4));
        Assert.Equal("Study C# async | Round 1 of 2, break | 06:00", screen.TimerBar);
        Pass(screen, TimeSpan.FromMinutes(6));
        Assert.Equal("Study C# async | Round 2 of 2, focus | 50:00", screen.TimerBar);
        Pass(screen, TimeSpan.FromMinutes(50));

        Assert.Null(screen.TimerBar);
        Assert.Equal("[x] Study C# async | every day | 2 x 50/10", screen.Items("Study")[0]);
        // Breaks are not logged.
        Assert.Equal(["Study C# async: 3000 (finished)", "Study C# async: 3000 (finished)"], SavedTime());
    }

    [AvaloniaFact]
    public void After_a_sleep_past_several_phases_the_bar_shows_the_phase_and_time_that_are_right_now()
    {
        var screen = StartTimer("Study C# async");

        Pass(screen, TimeSpan.FromMinutes(75));

        Assert.Equal("Study C# async | Round 2 of 2, focus | 35:00", screen.TimerBar);
        Assert.Equal(["Study C# async: 3000 (finished)"], SavedTime());
        Pass(screen, Second);
        Assert.Equal("Study C# async | Round 2 of 2, focus | 34:59", screen.TimerBar);
    }

    [AvaloniaFact]
    public void Coming_back_to_the_window_catches_up_without_waiting_for_a_tick()
    {
        var screen = StartTimer("Stretch");
        // The clock moves on without the app being told, as when the computer wakes up.
        Clock.Advance(TimeSpan.FromMinutes(2));
        Quiet(screen);

        screen.Window.Activate();
        screen.Settle();

        Assert.Equal("Stretch | Countdown | 23:00", screen.TimerBar);
    }

    // Swallows the ticks the clock raises, so only what the test does next can make the app look at the clock.
    private static void Quiet(Screen screen) => ((Roma.App.Days.DayListViewModel)((Control)screen.Window.Content!).DataContext!).StopFollowingClock();

    [AvaloniaFact]
    public void A_restart_goes_on_with_the_running_timer_and_the_right_time_left()
    {
        var screen = StartTimer("Stretch");
        Pass(screen, TimeSpan.FromMinutes(12));

        Quit();
        Clock.Advance(TimeSpan.FromMinutes(3));
        screen = Start();

        Assert.Equal("Stretch | Countdown | 10:00", screen.TimerBar);
        Pass(screen, Second);
        Assert.Equal("Stretch | Countdown | 09:59", screen.TimerBar);
        Pass(screen, TimeSpan.FromMinutes(10));
        Assert.Null(screen.TimerBar);
        Assert.Equal("[x] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal(["Stretch: 1500 (finished)"], SavedTime());
        Assert.Single(SavedTimers());
    }

    [AvaloniaFact]
    public void A_restart_keeps_a_paused_timer_paused_with_the_time_left_it_had()
    {
        var screen = StartTimer("Study C# async");
        Pass(screen, TimeSpan.FromMinutes(55));
        screen.Click("Pause the timer");

        Quit();
        Clock.Advance(TimeSpan.FromHours(2));
        screen = Start();

        Assert.Equal("Study C# async | Round 1 of 2, break, paused | 05:00", screen.TimerBar);
        screen.Click("Resume the timer");
        Pass(screen, TimeSpan.FromMinutes(5));
        Assert.Equal("Study C# async | Round 2 of 2, focus | 50:00", screen.TimerBar);
    }

    [AvaloniaFact]
    public void A_timer_that_ended_while_Roma_was_closed_is_finished_at_the_next_start()
    {
        var screen = StartTimer("Stretch");
        var endsAt = SavedTimers().Single().PhaseEndsAtUtc;
        Pass(screen, TimeSpan.FromMinutes(5));

        Quit();
        Clock.Advance(TimeSpan.FromHours(3));
        // Nothing of the closed app is left to notice the end.
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(TimerRunState.Running, SavedTimers().Single().State);
        screen = Start();

        Assert.Null(screen.TimerBar);
        Assert.Equal("[x] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal(TimerRunState.Finished, SavedTimers().Single().State);
        Assert.Equal(["Stretch: 1500 (finished)"], SavedTime());
        // The check carries the time the timer ended, not the time Roma noticed.
        Assert.Equal(endsAt, SavedChecklist().RoutineChecks.Single().DoneAtUtc);
    }

    [AvaloniaFact]
    public void The_row_of_the_item_being_timed_is_marked_and_says_so_to_screen_readers()
    {
        var screen = StartTimer("Practice guitar");

        Assert.Equal("every day, 30 min, timer on", Avalonia.Automation.AutomationProperties.GetHelpText(screen.CheckBox("Practice guitar")));
        Assert.Equal("every day", Avalonia.Automation.AutomationProperties.GetHelpText(screen.CheckBox("Stretch")));
        Assert.Single(screen.Shown<Avalonia.Controls.Shapes.Ellipse>());

        screen.Click("Stop the timer");

        Assert.Equal("every day, 30 min", Avalonia.Automation.AutomationProperties.GetHelpText(screen.CheckBox("Practice guitar")));
        Assert.Empty(screen.Shown<Avalonia.Controls.Shapes.Ellipse>());
    }

    [AvaloniaFact]
    public void Checking_the_item_by_hand_leaves_its_timer_running()
    {
        var screen = StartTimer("Stretch");
        Pass(screen, TimeSpan.FromMinutes(5));

        screen.Click<CheckBox>("Stretch");

        Assert.Equal("[x] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal("Stretch | Countdown | 20:00", screen.TimerBar);
        Pass(screen, TimeSpan.FromMinutes(20));
        Assert.Null(screen.TimerBar);
        Assert.Equal("[x] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal(["Stretch: 1500 (finished)"], SavedTime());
    }

    [AvaloniaFact]
    public void Deleting_the_item_that_is_being_timed_stops_its_timer_and_logs_the_time_so_far()
    {
        var screen = StartTimer("Call the bank");
        Pass(screen, TimeSpan.FromMinutes(5));

        screen.Click("Delete Call the bank");

        Assert.Null(screen.TimerBar);
        Assert.Equal(2, screen.Items("Personal").Count);
        Assert.Equal(TimerRunState.Stopped, SavedTimers().Single().State);
        Assert.Equal(["Call the bank: 300"], SavedTime());
        Assert.Equal(2, SavedItems("Personal").Count);
    }

    [AvaloniaFact]
    public void Removing_a_routine_item_that_is_being_timed_stops_its_timer_only_once_the_question_is_answered()
    {
        var screen = StartTimer("Stretch");
        Pass(screen, TimeSpan.FromMinutes(5));

        screen.Click("Delete Stretch");
        Assert.Equal("Stretch | Countdown | 20:00", screen.TimerBar);
        screen.Click("Remove Stretch from today only");

        Assert.Null(screen.TimerBar);
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Call the bank"], screen.Items("Personal"));
        Assert.Equal(TimerRunState.Stopped, SavedTimers().Single().State);
        Assert.Equal(["Stretch: 300"], SavedTime());
    }

    [AvaloniaFact]
    public void A_timer_started_before_4_AM_keeps_running_into_the_new_day_and_checks_the_day_it_was_started_on()
    {
        SeedDay();
        Clock.Advance(TimeSpan.FromHours(18.75));
        var screen = Start();
        Assert.Equal("Tuesday, December 22", screen.Date);
        StartTimer(screen, "Stretch");

        Pass(screen, TimeSpan.FromMinutes(20));
        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Equal("Stretch | Countdown | 05:00", screen.TimerBar);
        Pass(screen, TimeSpan.FromMinutes(5));

        Assert.Null(screen.TimerBar);
        // The new day's Stretch is a fresh item. The one that was timed belongs to December 22.
        Assert.Equal("[ ] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal(Dec22, SavedChecklist().RoutineChecks.Single(c => c.IsDone).Day);
    }

    [AvaloniaFact]
    public void A_picker_closes_when_a_timer_from_the_day_before_finishes_its_item_and_takes_it_off_the_list()
    {
        SeedDay();
        Clock.Advance(TimeSpan.FromHours(18.75));
        var screen = Start();
        StartTimer(screen, "Call the bank");
        Pass(screen, TimeSpan.FromMinutes(20));
        Assert.Equal("[ ] Call the bank | carried from yesterday", screen.Items("Personal")[2]);

        screen.Click("Timer for Call the bank");
        Assert.Equal("Call the bank", screen.PickerTitle);
        Pass(screen, TimeSpan.FromMinutes(5));

        Assert.Null(screen.PickerTitle);
        Assert.Null(screen.TimerBar);
        Assert.Equal(2, screen.Items("Personal").Count);
        Assert.Equal(Dec22, SavedChecklist().OneOffItems.Single().DoneOn);
    }

    [AvaloniaFact]
    public void With_the_computers_own_clock_the_bar_counts_down_by_itself()
    {
        var screen = Start(time: TimeProvider.System);
        screen.Type("New section name", "Work");
        screen.Press(PhysicalKey.Enter);
        screen.Type("New item in Work", "Reply to Sam");
        screen.Press(PhysicalKey.Enter);
        StartTimer(screen, "Reply to Sam");
        Assert.Equal("Reply to Sam | Countdown | 25:00", screen.TimerBar);

        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (screen.TimerBar == "Reply to Sam | Countdown | 25:00" && waited.Elapsed < TimeSpan.FromSeconds(20))
        {
            Thread.Sleep(50);
        }

        Assert.Contains(screen.TimerBar, new[] { "Reply to Sam | Countdown | 24:59", "Reply to Sam | Countdown | 24:58" });
    }

    [AvaloniaFact]
    public void A_timer_change_that_cannot_be_saved_is_reported_and_the_bar_shows_what_is_saved()
    {
        var screen = StartTimer("Stretch");
        Pass(screen, TimeSpan.FromMinutes(5));
        Sql("ALTER TABLE TimeEntry RENAME TO Lost");

        screen.Click("Stop the timer");

        Assert.StartsWith("Roma could not save the timer, so the list and the timer are shown as they were last saved.", screen.SaveError);
        Assert.Equal("Stretch | Countdown | 20:00", screen.TimerBar);
        Assert.Equal(TimerRunState.Running, SavedTimers().Single().State);

        // Once the database works again, the same click goes through.
        Sql("ALTER TABLE Lost RENAME TO TimeEntry");
        Pass(screen, TimeSpan.FromMinutes(1));
        screen.Click("Stop the timer");

        Assert.Null(screen.SaveError);
        Assert.Null(screen.TimerBar);
        Assert.Equal(TimerRunState.Stopped, SavedTimers().Single().State);
        Assert.Equal(["Stretch: 360"], SavedTime());
    }

    [AvaloniaFact]
    public void A_finish_that_cannot_be_saved_does_not_check_the_item_until_it_is_saved()
    {
        var screen = StartTimer("Stretch");
        Sql("ALTER TABLE TimeEntry RENAME TO Lost");

        Pass(screen, TimeSpan.FromMinutes(25));

        Assert.StartsWith("Roma could not save the timer", screen.SaveError);
        Assert.Equal("[ ] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal("[ ] Stretch (every day)", SavedItems("Personal")[1]);

        Sql("ALTER TABLE Lost RENAME TO TimeEntry");
        Pass(screen, Second);

        Assert.Null(screen.SaveError);
        Assert.Null(screen.TimerBar);
        Assert.Equal("[x] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal(["Stretch: 1500 (finished)"], SavedTime());
    }

    [AvaloniaFact]
    public void When_the_saved_timer_cannot_be_read_back_nothing_changes_until_it_can()
    {
        var screen = StartTimer("Stretch");
        Sql("ALTER TABLE TimerRun RENAME TO Lost");

        screen.Click("Stop the timer");
        Assert.StartsWith("Roma could not save the timer or read what is saved, so nothing can be changed for now.", screen.SaveError);
        screen.Click<CheckBox>("Practice guitar");
        screen.Type("New item in Personal", "Water the plants");
        screen.Press(PhysicalKey.Enter);

        Assert.Equal("[ ] Practice guitar | every day | 30 min", screen.Items("Personal")[0]);
        Assert.Equal(3, screen.Items("Personal").Count);
        Assert.Equal("Water the plants", screen.TextBox("New item in Personal").Text);

        Sql("ALTER TABLE Lost RENAME TO TimerRun");
        screen.Press(PhysicalKey.Enter);

        Assert.Null(screen.SaveError);
        Assert.Equal(4, screen.Items("Personal").Count);
        Assert.Equal(4, SavedItems("Personal").Count);
        Assert.Equal("Stretch | Countdown | 25:00", screen.TimerBar);
    }

    [AvaloniaFact]
    public void A_tick_just_before_the_end_does_not_hold_the_finish_back_for_another_second()
    {
        var screen = StartTimer("Stretch");

        Pass(screen, TimeSpan.FromMinutes(25) - TimeSpan.FromMilliseconds(0.5));
        Assert.Equal("Stretch | Countdown | 00:00", screen.TimerBar);
        Pass(screen, TimeSpan.FromMilliseconds(50));

        Assert.Null(screen.TimerBar);
        Assert.Equal("[x] Stretch | every day", screen.Items("Personal")[1]);
    }

    [AvaloniaFact]
    public void Deleting_an_item_whose_timer_has_just_finished_it_on_the_day_before_only_takes_its_row_away()
    {
        SeedDay();
        Clock.Advance(TimeSpan.FromHours(18.75));
        var screen = Start();
        StartTimer(screen, "Call the bank");
        Pass(screen, TimeSpan.FromMinutes(20));
        Quiet(screen);
        Clock.Advance(TimeSpan.FromMinutes(6));

        screen.Click("Delete Call the bank");

        Assert.Null(screen.TimerBar);
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day"], screen.Items("Personal"));
        Assert.Equal(Dec22, SavedChecklist().OneOffItems.Single().DoneOn);
        Assert.Equal(["Call the bank: 1500 (finished)"], SavedTime());
    }

    [AvaloniaTheory]
    [InlineData("Timer for Stretch")]
    [InlineData("Delete Stretch")]
    public void Sleeping_into_a_new_day_with_a_timer_running_closes_what_was_open_on_a_row_of_the_day_before(string opened)
    {
        SeedDay();
        Clock.Advance(TimeSpan.FromHours(14));
        var screen = Start();
        StartTimer(screen, "Study C# async");
        screen.Click(opened);
        Assert.True(screen.PickerTitle is not null || screen.Has<Button>("Remove Stretch from today only"));

        // Asleep from 11 PM to 9 AM.
        Pass(screen, TimeSpan.FromHours(10));

        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Null(screen.PickerTitle);
        Assert.False(screen.Has<Button>("Remove Stretch from today only"));
        Assert.Equal("[ ] Stretch | every day", screen.Items("Personal")[1]);
    }

    [AvaloniaFact]
    public void Stopping_the_timer_as_a_new_day_starts_closes_a_delete_question_of_the_day_before()
    {
        SeedDay();
        Clock.Advance(TimeSpan.FromHours(18.75));
        var screen = Start();
        StartTimer(screen, "Study C# async");
        screen.Click("Delete Stretch");
        Quiet(screen);
        Clock.Advance(TimeSpan.FromMinutes(20));

        screen.Click("Stop the timer");

        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.False(screen.Has<Button>("Remove Stretch from today only"));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Using_a_row_that_is_gone_once_the_list_can_be_read_again_only_takes_the_row_away(bool delete)
    {
        var screen = StartTimer("Stretch");
        FailToSaveOrRead(() => screen.Click("Stop the timer"));
        var other = ChecklistStore.Load(RomaDatabase.Open(DbPath, Clock));
        other.Checklist.DeleteOneOffItem(Dec22, other.Checklist.OneOffItems.Single().Id);
        other.Save();

        if (delete)
        {
            screen.Click("Delete Call the bank");
        }
        else
        {
            screen.Click<CheckBox>("Call the bank");
        }

        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day"], screen.Items("Personal"));
        Assert.Equal("Stretch | Countdown | 25:00", screen.TimerBar);
    }

    [AvaloniaFact]
    public void Adding_to_a_section_that_was_never_saved_only_takes_the_section_away_once_the_list_can_be_read_again()
    {
        var screen = StartTimer("Stretch");
        Sql("CREATE TRIGGER NoSections BEFORE INSERT ON Section BEGIN SELECT RAISE(ABORT, 'no room'); END");
        screen.Type("New section name", "Errands");
        screen.Press(PhysicalKey.Enter);
        Assert.Equal(["Personal 0/3", "Study 0/1", "Errands 0/0"], screen.Sections);
        FailToSaveOrRead(() => screen.Click("Stop the timer"));

        screen.Type("New item in Errands", "Buy stamps");
        screen.Press(PhysicalKey.Enter);

        Assert.Equal(["Personal 0/3", "Study 0/1"], screen.Sections);
        Assert.StartsWith(ShownAsSaved, screen.SaveError);
    }

    [AvaloniaFact]
    public void Coming_back_to_the_window_shows_the_saved_list_and_timer_once_they_can_be_read_again()
    {
        var screen = StartTimer("Practice guitar");
        FailToRememberSetupOfStretch(screen);

        screen.Window.Activate();
        screen.Settle();

        Assert.StartsWith(ShownAsSaved, screen.SaveError);
        Assert.Equal("[ ] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal("Practice guitar | Countdown | 30:00", screen.TimerBar);
    }

    [AvaloniaFact]
    public void The_picker_opens_with_the_saved_setup_once_the_list_can_be_read_again()
    {
        var screen = StartTimer("Practice guitar");
        FailToRememberSetupOfStretch(screen);

        screen.Click("Timer for Stretch");

        Assert.False(screen.CheckBox("Remember this setup for Stretch").IsChecked);
        Assert.StartsWith(ShownAsSaved, screen.SaveError);
        Assert.Equal("[ ] Stretch | every day", screen.Items("Personal")[1]);
    }

    [AvaloniaFact]
    public void Collapsing_a_section_shows_the_saved_rows_once_the_list_can_be_read_again()
    {
        var screen = StartTimer("Practice guitar");
        FailToRememberSetupOfStretch(screen);

        screen.Click("Collapse Study, 0 of 1 done");

        Assert.Null(screen.SaveError);
        Assert.Equal("[ ] Stretch | every day", screen.Items("Personal")[1]);
        Assert.Equal("Practice guitar | Countdown | 30:00", screen.TimerBar);
        Assert.Empty(screen.Items("Study"));
    }

    [AvaloniaFact]
    public void Deleting_an_item_whose_timer_is_found_running_again_stops_that_timer()
    {
        var screen = StartTimer("Call the bank");
        Pass(screen, TimeSpan.FromMinutes(5));
        FailToSaveOrRead(() => screen.Click("Stop the timer"));

        screen.Click("Delete Call the bank");

        Assert.Null(screen.TimerBar);
        Assert.Equal(2, SavedItems("Personal").Count);
        Assert.Equal(TimerRunState.Stopped, SavedTimers().Single().State);
        Assert.Equal(["Call the bank: 300"], SavedTime());
    }

    private const string ShownAsSaved = "Roma could not save the timer, so the list and the timer are shown as they were last saved.";

    /// <summary>Makes a timer change while the timers can be neither saved nor read. Afterwards they can be again.</summary>
    private void FailToSaveOrRead(Action change)
    {
        Sql("ALTER TABLE TimerRun RENAME TO Lost");
        change();
        Sql("ALTER TABLE Lost RENAME TO TimerRun");
    }

    /// <summary>Leaves the row of Stretch showing a setup that was not saved.</summary>
    private void FailToRememberSetupOfStretch(Screen screen)
    {
        screen.Click("Timer for Stretch");
        screen.Click<CheckBox>("Remember this setup for Stretch");
        FailToSaveOrRead(() => screen.Click("Start the timer for Stretch"));
        Assert.Contains("nothing can be changed for now", screen.SaveError);
        Assert.Equal("[ ] Stretch | every day | 25 min", screen.Items("Personal")[1]);
    }

    [AvaloniaFact]
    public void The_bar_sits_below_the_list_so_it_never_covers_the_last_row()
    {
        Seed(list =>
        {
            var work = list.AddSection("Work").Id;
            for (var i = 1; i <= 20; i++)
            {
                list.AddOneOffItem(Dec22, work, $"Task {i}");
            }
        });
        var screen = Start(width: 360, height: 400);
        StartTimer(screen, "Task 1");

        var bar = screen.Shown<TimerBarView>().Single();
        var barTop = bar.TranslatePoint(default, screen.Window)!.Value.Y;
        var scroller = screen.CheckBox("Task 1").FindAncestorOfType<ScrollViewer>()!;
        Assert.True(barTop + bar.Bounds.Height <= screen.Window.ClientSize.Height, "The bar is outside the window.");
        Assert.True(scroller.TranslatePoint(default, screen.Window)!.Value.Y + scroller.Bounds.Height <= barTop, "The bar covers the list.");
        Assert.True(scroller.Bounds.Height >= 200, $"The list is only {scroller.Bounds.Height} high.");

        // Scrolled to its end, the last row and the field under the last section are whole above the bar.
        foreach (var last in new Control[] { screen.Button("Delete Task 20"), screen.Button("Add section") })
        {
            last.BringIntoView();
            screen.Settle();
            var top = last.TranslatePoint(default, screen.Window)!.Value.Y;
            Assert.True(top >= 0 && top + last.Bounds.Height <= barTop, $"{Screen.SpokenName(last)} spans {top} to {top + last.Bounds.Height}, and the bar starts at {barTop}.");
        }

        Assert.True(scroller.Offset.Y > 0, "The list is not scrolled.");
    }

    private long Count(string table)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={DbPath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table}";
        return (long)command.ExecuteScalar()!;
    }
}
