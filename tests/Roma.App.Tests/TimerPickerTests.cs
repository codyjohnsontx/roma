using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.App.Tests;

/// <summary>The timer picker, used through the window: what it opens with, what it accepts and what Start saves.</summary>
public sealed class TimerPickerTests : ScreenTest
{
    private const string StretchRow = "[ ] Stretch | every day";

    private void SeedDay() => Seed(list =>
    {
        var personal = list.AddSection("Personal").Id;
        list.AddRoutineItem(Dec22, personal, "Practice guitar", TimerSetup.Countdown(30));
        list.AddRoutineItem(Dec22, personal, "Stretch");
        list.AddOneOffItem(Dec22, personal, "Call the bank");
        list.AddRoutineItem(Dec22, list.AddSection("Study").Id, "Study C# async", TimerSetup.FocusRounds(50, 10, 2));
    });

    private Screen StartWithDay()
    {
        SeedDay();
        return Start();
    }

    [AvaloniaFact]
    public void Clicking_a_title_opens_the_picker_with_the_plain_defaults_when_the_item_has_no_setup()
    {
        var screen = StartWithDay();
        Assert.Null(screen.PickerTitle);

        screen.Click("Timer for Stretch");

        Assert.Equal("Stretch", screen.PickerTitle);
        Assert.Equal(["Countdown", "25 minutes"], screen.Chosen);
        Assert.Equal("25", screen.TextBox("Custom minutes").Text);
        Assert.False(screen.CheckBox("Remember this setup for Stretch").IsChecked);
        Assert.True(screen.Button("Start the timer for Stretch").IsEnabled);
        Assert.Null(screen.PickerProblem);
        Assert.Null(screen.PickerStops);
        // The keyboard starts in the length, with the number selected, so typing replaces it.
        Assert.Equal("Custom minutes", screen.FocusedName);
        Assert.Equal("25", screen.TextBox("Custom minutes").SelectedText);
    }

    [AvaloniaFact]
    public void The_picker_opens_filled_in_with_a_saved_countdown()
    {
        var screen = StartWithDay();

        screen.Click("Timer for Practice guitar");

        Assert.Equal(["Countdown", "30 minutes"], screen.Chosen);
        Assert.Equal("30", screen.TextBox("Custom minutes").Text);
        Assert.True(screen.CheckBox("Remember this setup for Practice guitar").IsChecked);
    }

    [AvaloniaFact]
    public void The_picker_opens_filled_in_with_saved_rounds()
    {
        var screen = StartWithDay();

        screen.Click("Timer for Study C# async");

        Assert.Equal(["Rounds", "50 minutes focus, 10 minutes break"], screen.Chosen);
        Assert.Equal("50", screen.TextBox("Focus minutes").Text);
        Assert.Equal("10", screen.TextBox("Break minutes").Text);
        Assert.Equal("2", screen.TextBox("Number of rounds").Text);
        Assert.True(screen.CheckBox("Remember this setup for Study C# async").IsChecked);
        Assert.Equal("Focus minutes", screen.FocusedName);
        Assert.False(screen.Has<TextBox>("Custom minutes"));
    }

    [AvaloniaFact]
    public void Countdown_offers_15_25_30_45_and_60_minutes_and_Rounds_offers_25_5_and_50_10_with_4_rounds()
    {
        var screen = StartWithDay();
        screen.Click("Timer for Stretch");

        Assert.Equal(
            ["Countdown", "Rounds", "15 minutes", "25 minutes", "30 minutes", "45 minutes", "60 minutes"],
            screen.Shown<RadioButton>().Select(Screen.SpokenName));

        screen.Click("Rounds");

        Assert.Equal(
            ["Countdown", "Rounds", "25 minutes focus, 5 minutes break", "50 minutes focus, 10 minutes break"],
            screen.Shown<RadioButton>().Select(Screen.SpokenName));
        Assert.Equal(["Rounds", "25 minutes focus, 5 minutes break"], screen.Chosen);
        Assert.Equal("25", screen.TextBox("Focus minutes").Text);
        Assert.Equal("5", screen.TextBox("Break minutes").Text);
        Assert.Equal("4", screen.TextBox("Number of rounds").Text);
    }

    [AvaloniaFact]
    public void A_preset_fills_in_its_length_and_a_custom_length_shows_no_preset_as_chosen()
    {
        var screen = StartWithDay();
        screen.Click("Timer for Stretch");

        screen.Click("45 minutes");
        Assert.Equal("45", screen.TextBox("Custom minutes").Text);
        Assert.Equal(["Countdown", "45 minutes"], screen.Chosen);

        screen.Replace("Custom minutes", "20");
        Assert.Equal(["Countdown"], screen.Chosen);

        screen.Replace("Custom minutes", "60");
        Assert.Equal(["Countdown", "60 minutes"], screen.Chosen);

        screen.Click("Rounds");
        screen.Click("50 minutes focus, 10 minutes break");
        Assert.Equal("50", screen.TextBox("Focus minutes").Text);
        Assert.Equal("10", screen.TextBox("Break minutes").Text);
        screen.Replace("Break minutes", "15");
        Assert.Equal(["Rounds"], screen.Chosen);

        // Each kind keeps what was set for it.
        screen.Click("Countdown");
        Assert.Equal("60", screen.TextBox("Custom minutes").Text);
    }

    [AvaloniaTheory]
    [InlineData("0")]
    [InlineData("601")]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("2.5")]
    [InlineData("-5")]
    public void A_custom_length_that_is_not_1_to_600_whole_minutes_is_explained_and_cannot_be_started(string typed)
    {
        var screen = StartWithDay();
        screen.Click("Timer for Stretch");

        screen.Type(typed);
        if (typed.Length == 0)
        {
            screen.Press(PhysicalKey.Backspace);
        }

        Assert.Equal("Minutes must be a whole number from 1 to 600.", screen.PickerProblem);
        Assert.False(screen.Button("Start the timer for Stretch").IsEnabled);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Stretch", screen.PickerTitle);
        Assert.Null(screen.TimerBar);
        Assert.Empty(SavedTimers());

        screen.Replace("Custom minutes", "600");
        Assert.Null(screen.PickerProblem);
        screen.Click("Start the timer for Stretch");
        Assert.Equal("Stretch | Countdown | 10:00:00", screen.TimerBar);
    }

    [AvaloniaFact]
    public void Custom_rounds_have_limits_too_and_the_message_names_the_field()
    {
        var screen = StartWithDay();
        screen.Click("Timer for Stretch");
        screen.Click("Rounds");

        screen.Replace("Focus minutes", "0");
        Assert.Equal("Focus minutes must be a whole number from 1 to 600.", screen.PickerProblem);
        screen.Replace("Focus minutes", "40");
        screen.Replace("Break minutes", "700");
        Assert.Equal("Break minutes must be a whole number from 1 to 600.", screen.PickerProblem);
        screen.Replace("Break minutes", "8");
        screen.Replace("Number of rounds", "21");
        Assert.Equal("Rounds must be a whole number from 1 to 20.", screen.PickerProblem);
        Assert.False(screen.Button("Start the timer for Stretch").IsEnabled);
        // A length that is wrong for the kind that is not shown does not stand in the way.
        screen.Click("Countdown");
        Assert.Null(screen.PickerProblem);
        screen.Click("Rounds");

        screen.Replace("Number of rounds", "3");
        Assert.Null(screen.PickerProblem);
        screen.Click("Start the timer for Stretch");

        Assert.Equal("Stretch | Round 1 of 3, focus | 40:00", screen.TimerBar);
        Assert.Equal(TimerSetup.FocusRounds(40, 8, 3), SavedTimers().Single().Setup);
    }

    [AvaloniaFact]
    public void Start_starts_the_timer_shows_the_bar_and_saves_it()
    {
        var screen = StartWithDay();

        screen.Click("Timer for Stretch");
        screen.Click("Start the timer for Stretch");

        Assert.Null(screen.PickerTitle);
        Assert.Equal("Stretch | Countdown | 25:00", screen.TimerBar);
        var saved = SavedTimers().Single();
        Assert.Equal(TimerRunState.Running, saved.State);
        Assert.Equal(TimerSetup.Countdown(25), saved.Setup);
        Assert.Equal(Clock.GetUtcNow().UtcDateTime.AddMinutes(25), saved.PhaseEndsAtUtc);
        // Remember was not checked, so the item has no setup of its own.
        Assert.Equal(StretchRow, screen.Items("Personal")[1]);
        Assert.Null(Saved().Sections[0].Items[1].TimerSetup);
        // The keyboard is back on the title the picker was opened from.
        Assert.Equal("Timer for Stretch", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Remember_saves_the_setup_on_the_item_at_Start_and_the_picker_opens_with_it_next_time()
    {
        var screen = StartWithDay();

        screen.Click("Timer for Stretch");
        screen.Type("20");
        screen.Click<CheckBox>("Remember this setup for Stretch");
        Assert.Equal(StretchRow, screen.Items("Personal")[1]);
        screen.Click("Start the timer for Stretch");

        Assert.Equal(StretchRow + " | 20 min", screen.Items("Personal")[1]);
        Assert.Equal(TimerSetup.Countdown(20), Saved().Sections[0].Items[1].TimerSetup);

        screen = Start();
        screen.Click("Timer for Stretch");
        Assert.Equal("20", screen.TextBox("Custom minutes").Text);
        Assert.True(screen.CheckBox("Remember this setup for Stretch").IsChecked);
    }

    [AvaloniaFact]
    public void Starting_without_Remember_leaves_the_items_saved_setup_as_it_was()
    {
        var screen = StartWithDay();

        screen.Click("Timer for Practice guitar");
        screen.Click("Rounds");
        screen.Click<CheckBox>("Remember this setup for Practice guitar");
        screen.Click("Start the timer for Practice guitar");

        Assert.Equal("Practice guitar | Round 1 of 4, focus | 25:00", screen.TimerBar);
        Assert.Equal("[ ] Practice guitar | every day | 30 min", screen.Items("Personal")[0]);
        Assert.Equal(TimerSetup.Countdown(30), Saved().Sections[0].Items[0].TimerSetup);
    }

    [AvaloniaFact]
    public void Cancel_Escape_and_a_click_beside_the_picker_close_it_and_start_or_save_nothing()
    {
        var screen = StartWithDay();

        screen.Click("Timer for Stretch");
        screen.Type("20");
        screen.Click<CheckBox>("Remember this setup for Stretch");
        screen.Click("Cancel the timer");
        Assert.Null(screen.PickerTitle);
        Assert.Equal("Timer for Stretch", screen.FocusedName);

        screen.Click("Timer for Stretch");
        // Nothing of the cancelled try is left.
        Assert.Equal("25", screen.TextBox("Custom minutes").Text);
        screen.Press(PhysicalKey.Escape);
        Assert.Null(screen.PickerTitle);
        Assert.Equal("Timer for Stretch", screen.FocusedName);

        screen.Click("Timer for Stretch");
        screen.Window.MouseDown(new Avalonia.Point(8, 8), MouseButton.Left);
        screen.Window.MouseUp(new Avalonia.Point(8, 8), MouseButton.Left);
        Assert.Null(screen.PickerTitle);

        Assert.Null(screen.TimerBar);
        Assert.Empty(SavedTimers());
        Assert.Equal(StretchRow, screen.Items("Personal")[1]);
        Assert.Null(Saved().Sections[0].Items[1].TimerSetup);
    }

    [AvaloniaFact]
    public void While_the_picker_is_open_a_click_cannot_reach_the_list_behind_it()
    {
        var screen = StartWithDay();
        screen.Click("Timer for Stretch");

        // The top of the list is beside the picker, so the click closes the picker and checks nothing.
        var check = screen.CheckBox("Practice guitar");
        var middle = check.TranslatePoint(new Avalonia.Point(check.Bounds.Width / 2, check.Bounds.Height / 2), screen.Window)!.Value;
        screen.Window.MouseDown(middle, MouseButton.Left);
        screen.Window.MouseUp(middle, MouseButton.Left);

        Assert.Null(screen.PickerTitle);
        Assert.Equal("[ ] Practice guitar | every day | 30 min", screen.Items("Personal")[0]);
    }

    [AvaloniaFact]
    public void Enter_in_a_length_field_starts_the_timer()
    {
        var screen = StartWithDay();

        screen.Click("Timer for Stretch");
        screen.Type("5");
        screen.Press(PhysicalKey.Enter);

        Assert.Null(screen.PickerTitle);
        Assert.Equal("Stretch | Countdown | 05:00", screen.TimerBar);
    }

    [AvaloniaFact]
    public void The_picker_says_which_timer_Start_will_stop_and_stopping_it_logs_its_time_and_leaves_it_unchecked()
    {
        var screen = StartWithDay();
        screen.Click("Timer for Practice guitar");
        screen.Click("Start the timer for Practice guitar");
        Pass(screen, TimeSpan.FromMinutes(5));

        screen.Click("Timer for Stretch");
        Assert.Equal(
            "Starting stops the timer for \u201cPractice guitar\u201d. Its focus time so far is logged and it stays unchecked.",
            screen.PickerStops);
        screen.Click("Start the timer for Stretch");

        Assert.Equal("Stretch | Countdown | 25:00", screen.TimerBar);
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", StretchRow, "[ ] Call the bank"], screen.Items("Personal"));
        Assert.Equal([TimerRunState.Stopped, TimerRunState.Running], SavedTimers().Select(t => t.State));
        Assert.Equal(["Practice guitar: 300"], SavedTime());
        Assert.Equal(["[ ] Practice guitar (every day)", "[ ] Stretch (every day)", "[ ] Call the bank"], SavedItems("Personal"));
    }

    [AvaloniaFact]
    public void Cancelling_the_picker_leaves_the_running_timer_alone()
    {
        var screen = StartWithDay();
        screen.Click("Timer for Practice guitar");
        screen.Click("Start the timer for Practice guitar");
        Pass(screen, TimeSpan.FromMinutes(5));

        screen.Click("Timer for Stretch");
        screen.Click("Cancel the timer");

        Assert.Equal("Practice guitar | Countdown | 25:00", screen.TimerBar);
        Assert.Equal(TimerRunState.Running, SavedTimers().Single().State);
        Assert.Empty(SavedTime());
    }

    [AvaloniaFact]
    public void The_picker_of_the_item_that_is_being_timed_says_its_timer_starts_again()
    {
        var screen = StartWithDay();
        screen.Click("Timer for Practice guitar");
        screen.Click("Start the timer for Practice guitar");
        Pass(screen, TimeSpan.FromMinutes(10));

        screen.Click("Timer for Practice guitar");
        Assert.Equal("This item's timer is still going. Starting stops it, logs its focus time so far and starts again.", screen.PickerStops);
        screen.Click("Start the timer for Practice guitar");

        Assert.Equal("Practice guitar | Countdown | 30:00", screen.TimerBar);
        Assert.Equal(["Practice guitar: 600"], SavedTime());
    }

    [AvaloniaFact]
    public void The_picker_stops_saying_a_timer_will_stop_once_that_timer_has_finished()
    {
        var screen = StartWithDay();
        screen.Click("Timer for Practice guitar");
        screen.Click("Start the timer for Practice guitar");
        Pass(screen, TimeSpan.FromMinutes(29));
        screen.Click("Timer for Stretch");
        Assert.NotNull(screen.PickerStops);

        Pass(screen, TimeSpan.FromMinutes(1));

        Assert.Null(screen.PickerStops);
        Assert.Equal("Stretch", screen.PickerTitle);
        Assert.Equal("[x] Practice guitar | every day | 30 min", screen.Items("Personal")[0]);
    }

    [AvaloniaFact]
    public void A_picker_left_open_closes_when_the_new_day_starts_because_its_row_was_yesterdays()
    {
        var screen = StartWithDay();
        screen.Click("Timer for Call the bank");

        Pass(screen, TimeSpan.FromHours(19));

        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Null(screen.PickerTitle);
        Assert.Null(screen.TimerBar);
    }
}
