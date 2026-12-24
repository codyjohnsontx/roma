using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Roma.Core.Days;
using Xunit;

namespace Roma.App.Tests;

/// <summary>Draws the day list in each state, theme and size. The pictures are kept when ROMA_SCREENSHOTS names a folder.</summary>
public sealed class DayListScreenshotTests : ScreenTest
{
    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    [InlineData("Light", 1100, 800)]
    public void A_full_day(string theme, int width, int height)
    {
        SeedFullDay();
        var screen = Start(theme, width, height);

        AssertDrawn(screen, $"day-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void A_new_database(string theme)
    {
        var screen = Start(theme, 600, 720);

        AssertDrawn(screen, $"empty-{theme.ToLowerInvariant()}");
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 560)]
    public void Renaming_asking_and_collapsed(string theme, int width, int height)
    {
        SeedFullDay();
        var screen = Start(theme, width, height);
        screen.Click("Collapse Study, 1 of 2 done");
        screen.Click("Rename Work");
        screen.Click("Delete Stretch");

        AssertDrawn(screen, $"states-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Keyboard_focus_and_typing(string theme)
    {
        SeedFullDay();
        var screen = Start(theme, 600, 720);
        screen.Type("New item in Personal", "Water the plants");
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Space);
        AssertDrawn(screen, $"focus-check-{theme.ToLowerInvariant()}");

        screen.Press(PhysicalKey.Tab);
        AssertDrawn(screen, $"focus-button-{theme.ToLowerInvariant()}");
    }

    [AvaloniaFact]
    public void A_save_error()
    {
        SeedFullDay();
        var screen = Start("Light", 600, 720);
        Sql("DROP TABLE OneOffItem");
        screen.Type("New item in Personal", "Water the plants");
        screen.Press(PhysicalKey.Enter);

        AssertDrawn(screen, "save-error-light");
    }

    private Screen Start(string theme, int width, int height)
    {
        var screen = Start(width, height);
        screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        return screen;
    }

    private static void AssertDrawn(Screen screen, string name)
    {
        var frame = Screenshots.Capture(screen, name);

        Assert.Equal((int)screen.Window.ClientSize.Width, frame.PixelSize.Width);
        // The date is drawn in the ink colour on the window colour, with shades between at the edges of the letters.
        var title = screen.Shown<TextBlock>().Single(t => t.Name == "Date");
        var corner = title.TranslatePoint(default, screen.Window)!.Value;
        var colours = new HashSet<int>();
        for (var y = 0; y < (int)title.Bounds.Height; y++)
        {
            for (var x = 0; x < (int)title.Bounds.Width; x++)
            {
                colours.Add(Screenshots.ColourAt(frame, (int)corner.X + x, (int)corner.Y + y));
            }
        }

        Assert.True(colours.Count > 2, "The date was not drawn.");
    }

    private void SeedFullDay()
    {
        Seed(list =>
        {
            var personal = list.AddSection("Personal").Id;
            var work = list.AddSection("Work").Id;
            list.AddSection("Study");
            list.AddRoutineItem(Dec22, personal, "Practice Guitar 30 minutes", TimerSetup.Countdown(30));
            list.AddRoutineItem(Dec22, personal, "Stretch", TimerSetup.Countdown(10));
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
