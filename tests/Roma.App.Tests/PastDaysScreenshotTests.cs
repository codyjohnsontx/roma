using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Roma.App.Timers;
using Xunit;

namespace Roma.App.Tests;

/// <summary>
/// Draws today's list with its streaks, the past days and a past day, in each theme and size.
/// The pictures are kept when ROMA_SCREENSHOTS names a folder.
/// </summary>
public sealed class PastDaysScreenshotTests : PastDaysTest
{
    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    [InlineData("Light", 1100, 800)]
    public void Today_with_streaks(string theme, int width, int height)
    {
        SeedNineDays();
        var screen = Start(theme, width, height);

        AssertDrawn(screen, $"history-today-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    public void Today_with_a_timer_running(string theme, int width, int height)
    {
        SeedNineDays();
        var screen = Start(theme, width, height);
        screen.Click("Timer for Practice guitar");
        screen.Click("Start the timer for Practice guitar");
        Pass(screen, TimeSpan.FromSeconds(75));

        // The row of the timed item has everything on: the dot, both tags and the streak with this week's time.
        Assert.Equal("5 of 7 days, 2h 30m", screen.Streak("Practice guitar"));
        AssertDrawn(screen, $"history-today-timer-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    [InlineData("Light", 1100, 800)]
    public void The_days_to_pick_from(string theme, int width, int height)
    {
        SeedNineDays();
        var screen = Start(theme, width, height);
        screen.Click("Past days");

        AssertDrawn(screen, $"history-days-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaFact]
    public void The_days_with_a_timer_running_at_the_smallest_size()
    {
        SeedNineDays();
        var screen = Start("Light", 360, 400);
        screen.Click("Timer for Practice guitar");
        screen.Click("Start the timer for Practice guitar");
        screen.Click("Past days");
        Pass(screen, TimeSpan.FromSeconds(75));

        Assert.Equal("Practice guitar | Countdown | 28:45", screen.TimerBar);
        AssertDrawn(screen, "history-days-timer-light-360x400");
        AssertTheBarCoversNothing(screen);

        screen.OpenPastDay("Monday, December 21");
        AssertTheBarCoversNothing(screen);
    }

    private static void AssertTheBarCoversNothing(Screen screen)
    {
        var bar = Place(screen, screen.Shown<TimerBarView>().Single());
        Assert.True(new Rect(screen.Window.ClientSize).Contains(bar), $"The bar spans {bar}.");
        var barButtons = screen.Shown<Button>(screen.Shown<TimerBarView>().Single()).ToList();
        var rows = screen.Shown<Border>().Where(b => b.Classes.Contains("row")).ToList();
        Assert.NotEmpty(rows);
        foreach (var control in rows.Cast<Control>().Concat(screen.Shown<Button>().Except(barButtons)))
        {
            control.BringIntoView();
            screen.Settle();
            var place = Place(screen, control);
            Assert.True(place.Y >= -0.5 && place.Bottom <= bar.Y + 0.5, $"{control.GetType().Name} \"{control.Name}\" spans {place}, and the bar starts at {bar.Y}.");
        }
    }

    private static Rect Place(Screen screen, Control control) =>
        new(control.TranslatePoint(default, screen.Window)!.Value, control.Bounds.Size);

    [AvaloniaTheory]
    [InlineData("Light", 600, 720, 21)]
    [InlineData("Dark", 600, 720, 21)]
    [InlineData("Light", 360, 400, 21)]
    [InlineData("Dark", 360, 400, 21)]
    [InlineData("Light", 1100, 800, 21)]
    [InlineData("Light", 600, 720, 16)]
    [InlineData("Dark", 360, 560, 16)]
    public void A_past_day(string theme, int width, int height, int decemberDay)
    {
        SeedNineDays();
        var screen = Start(theme, width, height);
        screen.Click("Past days");
        screen.OpenPastDay(Dec(decemberDay).ToString("dddd, MMMM d", System.Globalization.CultureInfo.InvariantCulture));

        AssertDrawn(screen, $"history-day{decemberDay}-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void No_past_days_yet(string theme)
    {
        var screen = Start(theme, 600, 720);
        screen.Click("Past days");

        AssertDrawn(screen, $"history-none-{theme.ToLowerInvariant()}");
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Keyboard_focus_on_a_day_and_on_the_way_back(string theme)
    {
        SeedNineDays();
        var screen = Start(theme, 600, 720);
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Enter);
        screen.Press(PhysicalKey.Tab);
        AssertDrawn(screen, $"history-focus-day-{theme.ToLowerInvariant()}");

        screen.Press(PhysicalKey.Enter);
        AssertDrawn(screen, $"history-focus-back-{theme.ToLowerInvariant()}");
    }

    [AvaloniaFact]
    public void A_day_with_long_names_and_a_day_with_nothing_on_it()
    {
        SeedLongNamesThenNothing();
        var screen = Start("Light", 360, 560);
        screen.Click("Past days");
        AssertDrawn(screen, "history-days-odd-light-360x560");

        screen.OpenPastDay("Saturday, December 19");
        AssertDrawn(screen, "history-day-long-light-360x560");

        screen.OpenAnotherPastDay("Sunday, December 20");
        AssertDrawn(screen, "history-day-nothing-light-360x560");
    }

    private Screen Start(string theme, int width, int height)
    {
        var screen = Start(width, height);
        screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        return screen;
    }

    private static void AssertDrawn(Screen screen, string name) => Screenshots.AssertDrawn(screen, Screenshots.Capture(screen, name));
}
