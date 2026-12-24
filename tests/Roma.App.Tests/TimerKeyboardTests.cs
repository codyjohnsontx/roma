using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Roma.App.Timers;
using Roma.Core.Days;
using Xunit;

namespace Roma.App.Tests;

/// <summary>The timer picker and bar without a mouse, with a screen reader, in both themes and at the smallest window size.</summary>
public sealed class TimerKeyboardTests : ScreenTest
{
    private const RawInputModifiers Shift = RawInputModifiers.Shift;
    private const string LongTitle = "Write the release notes for the December update and send them round";

    private void SeedDay() => Seed(list =>
    {
        var work = list.AddSection("Work").Id;
        list.AddOneOffItem(Dec22, work, "Reply to Sam");
        list.AddOneOffItem(Dec22, work, LongTitle, TimerSetup.FocusRounds(50, 10, 2));
    });

    [AvaloniaFact]
    public void A_timer_can_be_set_started_paused_and_stopped_with_the_keyboard_alone()
    {
        SeedDay();
        var screen = Start();

        // The title of a row is a button between its check box and its Delete button. Enter opens the picker.
        TabTo(screen, "Reply to Sam");
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Timer for Reply to Sam", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Reply to Sam", screen.PickerTitle);
        Assert.Equal("Custom minutes", screen.FocusedName);

        // Back to the last preset. Space chooses it.
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("60 minutes", screen.FocusedName);
        screen.Press(PhysicalKey.Space);
        Assert.Equal(["Countdown", "60 minutes"], screen.Chosen);

        // On through the length, Remember, Cancel and Start.
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Custom minutes", screen.FocusedName);
        screen.Type("9");
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Remember this setup for Reply to Sam", screen.FocusedName);
        screen.Press(PhysicalKey.Space);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Cancel the timer", screen.FocusedName);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Start the timer for Reply to Sam", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);

        Assert.Null(screen.PickerTitle);
        Assert.Equal("Reply to Sam | Countdown | 09:00", screen.TimerBar);
        Assert.Equal(["[ ] Reply to Sam | 9 min", $"[ ] {LongTitle} | 2 x 50/10"], screen.Items("Work"));
        Assert.Equal("Timer for Reply to Sam", screen.FocusedName);

        // The bar comes after the list. Space pauses and resumes, and Enter on Stop stops.
        TabTo(screen, "Pause the timer");
        screen.Press(PhysicalKey.Space);
        Assert.Equal("Resume the timer", screen.FocusedName);
        Assert.Equal("Reply to Sam | Countdown, paused | 09:00", screen.TimerBar);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Pause the timer", screen.FocusedName);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Stop the timer", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);

        Assert.Null(screen.TimerBar);
        Assert.Equal("Timer for Reply to Sam", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Tab_goes_round_inside_the_open_picker_and_never_reaches_the_list_behind_it()
    {
        SeedDay();
        var screen = Start();
        screen.Click($"Timer for {LongTitle}");

        var forwards = new List<string?>();
        for (var i = 0; i < 9; i++)
        {
            screen.Press(PhysicalKey.Tab);
            forwards.Add(screen.FocusedName);
        }

        Assert.Equal(
            [
                "Break minutes", "Number of rounds", $"Remember this setup for {LongTitle}", "Cancel the timer", $"Start the timer for {LongTitle}",
                "Countdown", "Rounds", "25 minutes focus, 5 minutes break", "50 minutes focus, 10 minutes break",
            ],
            forwards);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Focus minutes", screen.FocusedName);

        for (var i = 0; i < 5; i++)
        {
            screen.Press(PhysicalKey.Tab, Shift);
        }

        Assert.Equal($"Start the timer for {LongTitle}", screen.FocusedName);
    }

    [AvaloniaFact]
    public void When_the_timer_finishes_with_the_keyboard_in_the_bar_the_keyboard_moves_to_the_item()
    {
        SeedDay();
        var screen = Start();
        screen.Click("Timer for Reply to Sam");
        screen.Press(PhysicalKey.Enter);
        TabTo(screen, "Stop the timer");

        Pass(screen, TimeSpan.FromMinutes(25));

        Assert.Null(screen.TimerBar);
        Assert.Equal("Timer for Reply to Sam", screen.FocusedName);
    }

    [AvaloniaFact]
    public void When_the_finish_takes_the_item_off_the_list_the_keyboard_moves_from_the_bar_to_the_first_button()
    {
        SeedDay();
        Clock.Advance(TimeSpan.FromHours(18.75));
        var screen = Start();
        screen.Click("Timer for Reply to Sam");
        screen.Press(PhysicalKey.Enter);
        Pass(screen, TimeSpan.FromMinutes(20));
        TabTo(screen, "Stop the timer");

        Pass(screen, TimeSpan.FromMinutes(5));

        Assert.Null(screen.TimerBar);
        Assert.Single(screen.Items("Work"));
        Assert.Equal("Past days", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Every_control_of_the_picker_and_the_bar_has_a_name_for_screen_readers_and_no_two_share_one()
    {
        SeedDay();
        var screen = Start();
        screen.Click("Timer for Reply to Sam");
        screen.Click("Start the timer for Reply to Sam");
        screen.Click($"Timer for {LongTitle}");
        screen.Replace("Number of rounds", "0");

        var controls = screen.Shown<Button>().Cast<Control>().Concat(screen.Shown<TextBox>()).ToList();
        var names = controls.Select(Screen.SpokenName).ToList();

        Assert.DoesNotContain(names, string.IsNullOrWhiteSpace);
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Contains("Pause the timer", names);
        Assert.Contains("Stop the timer", names);
        Assert.Contains("Countdown", names);
        Assert.Contains("50 minutes focus, 10 minutes break", names);
        Assert.Contains("Focus minutes", names);
        Assert.Contains($"Start the timer for {LongTitle}", names);

        // The time is read with what it is, and a change of phase or a wrong length is read out when it happens.
        Assert.Equal("25:00", Screen.SpokenName(Text(screen, "TimeLeft")));
        Assert.Equal("Time left", AutomationProperties.GetHelpText(Text(screen, "TimeLeft")));
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(Text(screen, "TimerPhase")));
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(Text(screen, "PickerProblem")));
        Assert.Equal(2, AutomationProperties.GetHeadingLevel(Text(screen, "PickerTitle")));
    }

    [AvaloniaFact]
    public void At_the_smallest_window_size_the_picker_fits_and_Start_and_Cancel_stay_in_view()
    {
        SeedDay();
        var screen = Start(width: 360, height: 400);
        screen.Click("Timer for Reply to Sam");
        screen.Click("Start the timer for Reply to Sam");
        screen.Click($"Timer for {LongTitle}");
        screen.Replace("Number of rounds", "0");
        Assert.NotNull(screen.PickerProblem);
        Assert.NotNull(screen.PickerStops);

        var window = new Rect(screen.Window.ClientSize);
        var picker = screen.Shown<TimerPickerView>().Single();
        var card = screen.Shown<Border>(picker).First(b => b.Classes.Contains("popup"));
        Assert.True(window.Contains(Place(screen, card)), $"The picker spans {Place(screen, card)}.");
        foreach (var control in screen.Shown<Button>(picker).Cast<Control>().Concat(screen.Shown<TextBox>(picker)).Concat(screen.Shown<TextBlock>(picker)))
        {
            var place = Place(screen, control);
            Assert.True(place.X >= 0 && place.Right <= window.Width, $"{control.GetType().Name} \"{Screen.SpokenName(control)}\" spans {place.X} to {place.Right}.");
        }

        Assert.True(window.Contains(Place(screen, screen.Button("Cancel the timer"))));
        Assert.True(window.Contains(Place(screen, screen.Button($"Start the timer for {LongTitle}"))));
        Assert.All(screen.Shown<TextBox>(picker), box => Assert.True(box.Bounds.Width >= 60, $"{Screen.SpokenName(box)} is {box.Bounds.Width} wide."));

        // What does not fit is reached by scrolling inside the picker, and the keyboard brings it into view.
        var scroller = screen.TextBox("Focus minutes").FindAncestorOfType<ScrollViewer>()!;
        var remember = screen.CheckBox($"Remember this setup for {LongTitle}");
        remember.Focus(NavigationMethod.Tab);
        screen.Settle();
        var scrollerPlace = Place(screen, scroller);
        var rememberPlace = Place(screen, remember);
        Assert.True(rememberPlace.Y >= scrollerPlace.Y - 0.5 && rememberPlace.Bottom <= scrollerPlace.Bottom + 0.5, $"Remember spans {rememberPlace}, inside {scrollerPlace}.");
    }

    [AvaloniaFact]
    public void At_the_smallest_window_size_the_bar_fits_with_a_long_title_and_the_longest_time()
    {
        SeedDay();
        var screen = Start(width: 360, height: 400);
        screen.Click($"Timer for {LongTitle}");
        screen.Replace("Focus minutes", "600");
        screen.Replace("Number of rounds", "20");
        screen.Click($"Start the timer for {LongTitle}");
        screen.Click("Pause the timer");
        Assert.Equal($"{LongTitle} | Round 1 of 20, focus, paused | 10:00:00", screen.TimerBar);

        var window = new Rect(screen.Window.ClientSize);
        var bar = screen.Shown<TimerBarView>().Single();
        Assert.True(window.Contains(Place(screen, bar)), $"The bar spans {Place(screen, bar)}.");
        var barBox = Place(screen, screen.Shown<Border>(bar).First(b => b.Classes.Contains("popup")));
        foreach (var control in screen.Shown<Button>(bar).Cast<Control>().Concat(screen.Shown<TextBlock>(bar)))
        {
            Assert.True(barBox.Contains(Place(screen, control)), $"\"{Screen.SpokenName(control)}\" spans {Place(screen, control)}, outside the bar at {barBox}.");
        }

        // The time and the buttons keep their full size; the title gives way.
        var time = Text(screen, "TimeLeft");
        Assert.True(time.Bounds.Width >= time.DesiredSize.Width);
        Assert.True(Text(screen, "TimerTitle").Bounds.Width >= 150, $"The title is {Text(screen, "TimerTitle").Bounds.Width} wide.");
    }

    [AvaloniaTheory]
    [InlineData("Light", 0xFAF7F5, 0xFFFFFF)]
    [InlineData("Dark", 0x1C1917, 0x272220)]
    public void The_picker_and_the_bar_follow_the_light_or_dark_theme(string theme, int windowColour, int panelColour)
    {
        SeedDay();
        var screen = Start();
        screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        screen.Click("Timer for Reply to Sam");
        screen.Click("Start the timer for Reply to Sam");

        var frame = Screenshots.Capture(screen);
        var bar = Place(screen, screen.Shown<Border>(screen.Shown<TimerBarView>().Single()).First(b => b.Classes.Contains("popup")));
        Assert.Equal(windowColour, Screenshots.ColourAt(frame, 3, 3));
        Assert.Equal(panelColour, Screenshots.ColourAt(frame, (int)bar.X + 6, (int)bar.Center.Y));

        screen.Click($"Timer for {LongTitle}");
        frame = Screenshots.Capture(screen);
        var card = Place(screen, screen.Shown<Border>(screen.Shown<TimerPickerView>().Single()).First(b => b.Classes.Contains("popup")));
        Assert.Equal(panelColour, Screenshots.ColourAt(frame, (int)card.X + 6, (int)card.Y + 6));
        // The list behind the picker is dimmed.
        Assert.NotEqual(windowColour, Screenshots.ColourAt(frame, 3, 3));
    }

    private static TextBlock Text(Screen screen, string name) => screen.Shown<TextBlock>().Single(t => t.Name == name);

    private static Rect Place(Screen screen, Control control) =>
        new(control.TranslatePoint(default, screen.Window)!.Value, control.Bounds.Size);

    private static void TabTo(Screen screen, string name)
    {
        for (var i = 0; i < 40 && screen.FocusedName != name; i++)
        {
            screen.Press(PhysicalKey.Tab);
        }

        Assert.Equal(name, screen.FocusedName);
    }
}
