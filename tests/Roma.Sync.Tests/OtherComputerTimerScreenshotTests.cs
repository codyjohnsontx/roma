using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Roma.App.Tests;
using Roma.App.Timers;
using Roma.Core.Days;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>
/// Draws the bar for a timer that another computer runs, on today's list and on Past days, in each theme and size.
/// The pictures are kept when ROMA_SCREENSHOTS names a folder.
/// </summary>
public sealed class OtherComputerTimerScreenshotTests : SyncTest
{
    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    public async Task The_bar_for_a_running_timer_on_today_and_on_Past_days(string theme, int width, int height)
    {
        var (mac, windows) = await TwoComputersWithSomeDays(theme, width, height);
        mac.StartTimer("Practice guitar", minutes: 30);
        mac.Pass(TimeSpan.FromSeconds(83));
        windows.Pass(TimeSpan.FromSeconds(83));
        await mac.Syncs();
        await windows.Syncs();

        Assert.Equal("Practice guitar | Countdown | 28:37 | On another computer", windows.Screen.TimerBar);
        AssertDrawn(windows, $"elsewhere-today-{theme.ToLowerInvariant()}-{width}x{height}");

        windows.Screen.Click("Past days");
        AssertDrawn(windows, $"elsewhere-past-days-{theme.ToLowerInvariant()}-{width}x{height}");

        windows.Screen.OpenPastDay(windows.Screen.PastDays[0].Split(" | ")[0]);
        AssertDrawn(windows, $"elsewhere-past-day-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    public async Task The_picker_that_warns_and_the_bar_for_paused_rounds(string theme, int width, int height)
    {
        var (mac, windows) = await TwoComputersWithSomeDays(theme, width, height);
        mac.StartRounds("Write release notes", focusMinutes: 50, breakMinutes: 10, rounds: 2);
        mac.Pass(TimeSpan.FromSeconds(200));
        windows.Pass(TimeSpan.FromSeconds(200));
        await mac.Syncs();
        await windows.Syncs();
        windows.Screen.Click("Timer for Call the bank");

        var warning = windows.Screen.Shown<TextBlock>().Single(t => t.Name == "PickerStops");
        warning.BringIntoView();
        Screenshots.AssertDrawn(windows.Screen, warning, $"elsewhere-picker-{theme.ToLowerInvariant()}-{width}x{height}");
        windows.Screen.Click("Cancel the timer");

        // The longest words the bar can have beside the tag.
        mac.Screen.Click("Pause the timer");
        await mac.Syncs();
        await windows.Syncs();
        Assert.Equal("Write release notes | Round 1 of 2, focus, paused | 46:40 | On another computer", windows.Screen.TimerBar);
        AssertDrawn(windows, $"elsewhere-paused-{theme.ToLowerInvariant()}-{width}x{height}");

        windows.Screen.Click("Past days");
        AssertDrawn(windows, $"elsewhere-paused-past-days-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    /// <summary>Draws the window, keeps the picture and checks that the bar's words were drawn and that the bar is inside the window and covers no row.</summary>
    private static void AssertDrawn(Computer computer, string name)
    {
        var screen = computer.Screen;
        Screenshots.AssertDrawn(screen, screen.Shown<TextBlock>().Single(t => t.Name == "TimerElsewhere"), name);

        var bar = Place(screen, screen.Shown<TimerBarView>().Single());
        Assert.True(new Rect(screen.Window.ClientSize).Contains(bar), $"The bar spans {bar}.");
        Assert.All(
            screen.Shown<TextBlock>(screen.Shown<TimerBarView>().Single()),
            text => Assert.True(bar.Contains(Place(screen, text)), $"\"{text.Text}\" spans {Place(screen, text)} and the bar {bar}."));
        Assert.All(
            screen.Shown<Border>().Where(b => b.Classes.Contains("row")),
            row => Assert.False(bar.Intersects(Place(screen, row).Intersect(Place(screen, screen.Shown<ScrollViewer>().First()))), "The bar covers a row."));
    }

    private static Rect Place(Screen screen, Control control) =>
        new(control.TranslatePoint(default, screen.Window)!.Value, control.Bounds.Size);

    /// <summary>
    /// Two synced computers of one person with a list that has been used for three days. The second one's window has this theme and size.
    /// </summary>
    private async Task<(Computer Mac, Computer Windows)> TwoComputersWithSomeDays(string theme, int width, int height)
    {
        var mac = NewComputer();
        var windows = NewComputer();
        windows.Clock.Now = mac.Clock.Now;
        var now = mac.Clock.Now;
        mac.Clock.Now = now.AddDays(-3);
        mac.Change(list =>
        {
            var personal = list.AddSection("Personal").Id;
            var work = list.AddSection("Work").Id;
            list.AddRoutineItem(list.Today, personal, "Practice guitar", TimerSetup.Countdown(30));
            list.AddRoutineItem(list.Today, personal, "Stretch");
            list.AddOneOffItem(list.Today, personal, "Call the bank");
            list.AddRoutineItem(list.Today, work, "Inbox to zero", TimerSetup.Countdown(15));
            Done(list, "Practice guitar", "Inbox to zero");
        });
        mac.Clock.Now = now.AddDays(-2);
        mac.Change(list => Done(list, "Practice guitar", "Stretch"));
        mac.Clock.Now = now.AddDays(-1);
        mac.Change(list =>
        {
            list.AddOneOffItem(list.Today, list.Sections.Single(s => s.Name == "Work").Id, "Write release notes", TimerSetup.FocusRounds(50, 10, 2));
            Done(list, "Inbox to zero");
        });
        mac.Clock.Now = now;
        mac.Change(list => Done(list, "Stretch"));
        mac.Start();
        await mac.SignIn();
        await windows.SignIn();
        windows.Screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        windows.Screen.Window.Width = width;
        windows.Screen.Window.Height = height;
        windows.Screen.Settle();
        return (mac, windows);

        static void Done(Checklist list, params string[] titles)
        {
            foreach (var item in list.GetToday().Sections.SelectMany(s => s.Items).Where(i => titles.Contains(i.Title)))
            {
                list.SetDone(list.Today, item.Kind, item.Id, true);
            }
        }
    }
}
