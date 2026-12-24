using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Roma.Core.Days;
using Xunit;

namespace Roma.App.Tests;

/// <summary>Draws the timer picker and the timer bar in each state, theme and size. The pictures are kept when ROMA_SCREENSHOTS names a folder.</summary>
public sealed class TimerScreenshotTests : ScreenTest
{
    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    [InlineData("Light", 1100, 800)]
    public void The_picker_with_a_saved_countdown(string theme, int width, int height)
    {
        var screen = Start(theme, width, height);
        screen.Click("Timer for Practice Guitar 30 minutes");

        AssertDrawn(screen, "PickerTitle", $"picker-countdown-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    public void The_picker_with_rounds_while_another_timer_runs(string theme, int width, int height)
    {
        var screen = Start(theme, width, height);
        StartTimer(screen, "Stretch");
        Pass(screen, TimeSpan.FromSeconds(83));
        screen.Click("Timer for Study C# async");

        AssertDrawn(screen, "PickerTitle", $"picker-rounds-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    public void The_picker_with_a_length_out_of_range(string theme, int width, int height)
    {
        var screen = Start(theme, width, height);
        screen.Click("Timer for Call the bank");
        screen.Type("900");
        AssertDrawn(screen, "PickerProblem", $"picker-problem-{theme.ToLowerInvariant()}-{width}x{height}");

        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Tab);
        AssertDrawn(screen, "PickerProblem", $"picker-focus-option-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void The_picker_with_the_keyboard_on_Start(string theme)
    {
        var screen = Start(theme, 600, 720);
        screen.Click("Timer for Call the bank");
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Tab);

        AssertDrawn(screen, "PickerTitle", $"picker-focus-start-{theme.ToLowerInvariant()}");
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    [InlineData("Light", 1100, 800)]
    public void The_bar_while_a_countdown_runs(string theme, int width, int height)
    {
        var screen = Start(theme, width, height);
        StartTimer(screen, "Practice Guitar 30 minutes");
        Pass(screen, TimeSpan.FromSeconds(326));

        AssertDrawn(screen, "TimeLeft", $"bar-countdown-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    public void The_bar_paused_in_a_break_with_the_list_scrolled_to_its_end(string theme, int width, int height)
    {
        var screen = Start(theme, width, height);
        StartTimer(screen, "Study C# async");
        Pass(screen, TimeSpan.FromMinutes(27));
        screen.Click("Pause the timer");
        screen.Button("Add section").BringIntoView();

        AssertDrawn(screen, "TimeLeft", $"bar-paused-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void The_bar_with_the_keyboard_on_Stop_and_a_long_timer(string theme)
    {
        var screen = Start(theme, 360, 400);
        screen.Click("Timer for Write release notes");
        screen.Replace("Focus minutes", "90");
        screen.Click("Start the timer for Write release notes");
        screen.Button("Stop the timer").Focus(NavigationMethod.Tab);

        AssertDrawn(screen, "TimeLeft", $"bar-focus-long-{theme.ToLowerInvariant()}");
    }

    [AvaloniaFact]
    public void The_bar_above_a_save_error()
    {
        var screen = Start("Light", 360, 400);
        StartTimer(screen, "Stretch");
        Sql("ALTER TABLE TimeEntry RENAME TO Lost");
        Pass(screen, TimeSpan.FromMinutes(3));
        screen.Click("Stop the timer");

        AssertDrawn(screen, "TimeLeft", "bar-save-error-light");
    }

    private Screen Start(string theme, int width, int height)
    {
        SeedFullDay();
        var screen = Start(width, height);
        screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        return screen;
    }

    private static void StartTimer(Screen screen, string item)
    {
        screen.Click($"Timer for {item}");
        screen.Click($"Start the timer for {item}");
    }

    private static void AssertDrawn(Screen screen, string text, string name) =>
        Screenshots.AssertDrawn(screen, screen.Shown<TextBlock>().Single(t => t.Name == text), name);

    private void SeedFullDay()
    {
        Seed(list =>
        {
            var personal = list.AddSection("Personal").Id;
            var work = list.AddSection("Work").Id;
            list.AddSection("Study");
            list.AddRoutineItem(Dec22, personal, "Practice Guitar 30 minutes", TimerSetup.Countdown(30));
            list.AddRoutineItem(Dec22, personal, "Stretch");
            list.AddOneOffItem(Dec22, personal, "Call the bank");
            list.AddRoutineItem(Dec22, work, "Inbox to zero", TimerSetup.Countdown(15));
        });
        Clock.Advance(TimeSpan.FromDays(1));
        var today = Dec22.AddDays(1);
        Seed(list =>
        {
            var work = list.Sections.Single(s => s.Name == "Work").Id;
            var study = list.Sections.Single(s => s.Name == "Study").Id;
            list.AddOneOffItem(today, work, "Write release notes", TimerSetup.FocusRounds(50, 10, 2));
            list.AddRoutineItem(today, study, "Study C# async", TimerSetup.FocusRounds(25, 5));
            var chapter = list.AddOneOffItem(today, study, "Read chapter 3");
            list.SetDone(today, ItemKind.OneOff, chapter.Id, true);
            list.SetDone(today, ItemKind.Routine, list.RoutineItems.Single(i => i.Title == "Inbox to zero").Id, true);
        });
    }
}
