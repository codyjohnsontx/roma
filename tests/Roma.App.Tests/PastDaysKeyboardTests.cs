using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Xunit;

namespace Roma.App.Tests;

/// <summary>The past days without a mouse, with a screen reader, in both themes and at the smallest window size.</summary>
public sealed class PastDaysKeyboardTests : PastDaysTest
{
    private const RawInputModifiers Shift = RawInputModifiers.Shift;

    [AvaloniaFact]
    public void The_past_days_can_be_used_with_the_keyboard_alone()
    {
        SeedNineDays();
        var screen = Start();

        // The first Tab lands on Past days. Enter opens them with the focus on the newest day.
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Past days", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Monday, December 21, 2 of 4 done, 1 hour 50 minutes logged", screen.FocusedName);

        // Tab goes down the days and Shift+Tab back up, to the way back to today.
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Sunday, December 20, 1 of 3 done, 30 minutes logged", screen.FocusedName);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Saturday, December 19, 0 of 3 done", screen.FocusedName);
        screen.Press(PhysicalKey.Tab, Shift);
        screen.Press(PhysicalKey.Tab, Shift);
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Back to today", screen.FocusedName);

        // The arrow keys walk the days too, and stop at the first and the last.
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.ArrowUp);
        Assert.Equal("Monday, December 21, 2 of 4 done, 1 hour 50 minutes logged", screen.FocusedName);
        screen.Press(PhysicalKey.ArrowDown);
        screen.Press(PhysicalKey.ArrowDown);
        Assert.Equal("Saturday, December 19, 0 of 3 done", screen.FocusedName);
        for (var i = 0; i < 9; i++)
        {
            screen.Press(PhysicalKey.ArrowDown);
        }

        Assert.Equal("Monday, December 14, 1 of 4 done", screen.FocusedName);
        for (var i = 0; i < 6; i++)
        {
            screen.Press(PhysicalKey.ArrowUp);
        }

        // Space opens a day, and the focus is on the way back to the days.
        Assert.Equal("Sunday, December 20, 1 of 3 done, 30 minutes logged", screen.FocusedName);
        screen.Press(PhysicalKey.Space);
        Assert.Equal("Sunday, December 20", screen.PastDate);
        Assert.Equal("Back to past days", screen.FocusedName);

        // Tab reaches the step buttons, and stepping keeps the focus on the button used.
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Previous day", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Friday, December 18", screen.PastDate);
        Assert.Equal("Previous day", screen.FocusedName);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Next day", screen.FocusedName);
        screen.Press(PhysicalKey.Space);
        Assert.Equal("Saturday, December 19", screen.PastDate);
        Assert.Equal("Next day", screen.FocusedName);

        // Escape goes back to the days, with the focus on the day that was open, and Escape again to today.
        screen.Press(PhysicalKey.Escape);
        Assert.Equal("Saturday, December 19, 0 of 3 done", screen.FocusedName);
        screen.Press(PhysicalKey.Escape);
        Assert.Equal("Tuesday, December 22", screen.Date);
        Assert.Equal("Past days", screen.FocusedName);
    }

    [AvaloniaFact]
    public void The_focus_outline_shows_when_the_keyboard_is_used_and_not_after_a_mouse_click()
    {
        SeedNineDays();
        var screen = Start();

        // With the mouse the focus still moves to where the keyboard would go on from, but it is not outlined.
        screen.Click("Past days");
        Assert.Equal("Monday, December 21, 2 of 4 done, 1 hour 50 minutes logged", screen.FocusedName);
        Assert.False(HasFocusOutline(screen));
        screen.OpenPastDay("Sunday, December 20");
        Assert.Equal("Back to past days", screen.FocusedName);
        Assert.False(HasFocusOutline(screen));
        screen.Click("Previous day");
        Assert.False(HasFocusOutline(screen));
        screen.Click("Back to past days");
        Assert.Equal("Saturday, December 19, 0 of 3 done", screen.FocusedName);
        Assert.False(HasFocusOutline(screen));
        screen.Click("Back to today");
        Assert.Equal("Past days", screen.FocusedName);
        Assert.False(HasFocusOutline(screen));

        // With the keyboard every one of those steps is outlined.
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Monday, December 21, 2 of 4 done, 1 hour 50 minutes logged", screen.FocusedName);
        Assert.True(HasFocusOutline(screen));
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Back to past days", screen.FocusedName);
        Assert.True(HasFocusOutline(screen));
        screen.Press(PhysicalKey.Escape);
        Assert.True(HasFocusOutline(screen));
        screen.Press(PhysicalKey.Escape);
        Assert.Equal("Past days", screen.FocusedName);
        Assert.True(HasFocusOutline(screen));
    }

    [AvaloniaFact]
    public void Every_control_of_the_past_days_has_a_name_for_screen_readers_and_no_two_share_one()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Past days");

        var days = screen.Shown<Button>().Select(Screen.SpokenName).ToList();
        Assert.Equal(9, days.Count);
        Assert.DoesNotContain(days, string.IsNullOrWhiteSpace);
        Assert.Equal(days.Count, days.Distinct().Count());

        screen.OpenPastDay("Wednesday, December 16");
        var controls = screen.Shown<Button>().Select(Screen.SpokenName).ToList();
        Assert.Equal(["Back to past days", "Previous day", "Next day", "Practice guitar", "Stretch", "Call the bank", "Inbox to zero"], controls);
    }

    [AvaloniaFact]
    public void A_screen_reader_gets_the_headings_the_check_states_and_the_logged_time_of_a_past_day()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Past days");
        Assert.Equal(1, AutomationProperties.GetHeadingLevel(screen.Shown<TextBlock>().Single(t => t.Name == "HistoryTitle")));
        Assert.Equal(2, AutomationProperties.GetHeadingLevel(screen.Shown<TextBlock>().Single(t => t.Name == "MonthName")));

        screen.OpenPastDay("Monday, December 21");

        var date = screen.Shown<TextBlock>().Single(t => t.Name == "PastDate");
        Assert.Equal(1, AutomationProperties.GetHeadingLevel(date));
        // Stepping to another day changes this text, and the change is read out.
        Assert.Equal("Polite", AutomationProperties.GetLiveSetting(date).ToString());
        Assert.Equal("2 of 4 done, 1 hour 50 minutes logged", Screen.SpokenName(screen.Shown<TextBlock>().Single(t => t.Name == "PastProgress")));
        Assert.Equal(
            ["Personal, 2 of 2 done", "Work, 0 of 2 done"],
            screen.Shown<TextBlock>().Where(t => t.Name == "SectionName").Select(Screen.SpokenName));
        Assert.All(screen.Shown<TextBlock>().Where(t => t.Name == "SectionName"), t => Assert.Equal(2, AutomationProperties.GetHeadingLevel(t)));

        var guitar = screen.CheckBox("Practice guitar");
        Assert.True(guitar.IsChecked);
        Assert.Equal("every day, 1 hour logged", AutomationProperties.GetHelpText(guitar));
        var notes = screen.CheckBox("Write release notes");
        Assert.False(notes.IsChecked);
        Assert.Equal("50 minutes logged", AutomationProperties.GetHelpText(notes));
        // The time at the end of a row is drawn short and said in full.
        Assert.Equal(["1h", "50m"], screen.Shown<TextBlock>().Where(t => t.Name == "Time").Select(t => t.Text));
        Assert.Equal(["1 hour logged", "50 minutes logged"], screen.Shown<TextBlock>().Where(t => t.Name == "Time").Select(Screen.SpokenName));
        Assert.Equal("every day", AutomationProperties.GetHelpText(screen.CheckBox("Inbox to zero")));

        screen.Click("Previous day");
        screen.Click("Previous day");
        screen.Click("Previous day");
        screen.Click("Previous day");
        screen.Click("Previous day");
        Assert.Equal("carried 2 days", AutomationProperties.GetHelpText(screen.CheckBox("Call the bank")));
    }

    [AvaloniaFact]
    public void A_routine_items_streak_is_read_after_its_tags_in_todays_list()
    {
        SeedNineDays();
        var screen = Start();

        Assert.Equal(
            "every day, 30 min, done 5 of the last 7 days, 2 hours 30 minutes this week",
            AutomationProperties.GetHelpText(screen.CheckBox("Practice guitar")));
        Assert.Equal("carried from yesterday", AutomationProperties.GetHelpText(screen.CheckBox("Write release notes")));
        // The text on the row is drawn short and said in full.
        var streak = screen.Shown<TextBlock>().First(t => t.Name == "Streak");
        Assert.Equal("5 of 7 days, 2h 30m", streak.Text);
        Assert.Equal("done 5 of the last 7 days, 2 hours 30 minutes this week", Screen.SpokenName(streak));
        // With no focus time this week neither says anything about time.
        Assert.Equal("every day, done 1 of the last 7 days", AutomationProperties.GetHelpText(screen.CheckBox("Stretch")));
    }

    [AvaloniaFact]
    public void A_long_past_day_scrolls_with_the_arrow_and_page_keys()
    {
        GoTo(Dec(21));
        Seed(list =>
        {
            var work = list.AddSection("Work").Id;
            for (var i = 1; i <= 30; i++)
            {
                list.AddOneOffItem(Dec(21), work, $"Task {i}");
            }
        });
        GoTo(Dec(22));
        var screen = Start(width: 360, height: 400);
        screen.Click("Past days");
        screen.OpenPastDay("Monday, December 21");
        var scroller = screen.Shown<TextBlock>().First(t => t.Name == "Title").FindAncestorOfType<ScrollViewer>()!;
        Assert.Equal(0, scroller.Offset.Y);

        // Nothing in the rows takes the focus, so these keys are the only way down the list without a mouse.
        screen.Press(PhysicalKey.ArrowDown);
        var afterLine = scroller.Offset.Y;
        Assert.True(afterLine > 0, "The down arrow did not scroll.");
        screen.Press(PhysicalKey.PageDown);
        Assert.True(scroller.Offset.Y > afterLine + 100, "Page Down did not scroll a page.");
        screen.Press(PhysicalKey.End);
        Assert.Equal(scroller.Extent.Height - scroller.Viewport.Height, scroller.Offset.Y, 1.0);
        screen.Press(PhysicalKey.PageUp);
        Assert.True(scroller.Offset.Y < scroller.Extent.Height - scroller.Viewport.Height);
        screen.Press(PhysicalKey.Home);
        Assert.Equal(0, scroller.Offset.Y);
        screen.Press(PhysicalKey.ArrowDown);
        screen.Press(PhysicalKey.ArrowUp);
        Assert.Equal(0, scroller.Offset.Y);
    }

    [AvaloniaFact]
    public void Opening_a_day_and_stepping_to_another_start_at_its_top()
    {
        GoTo(Dec(20));
        Seed(list =>
        {
            var work = list.AddSection("Work").Id;
            for (var i = 1; i <= 30; i++)
            {
                list.AddRoutineItem(Dec(20), work, $"Task {i}");
            }
        });
        GoTo(Dec(22));
        var screen = Start(width: 360, height: 400);
        screen.Click("Past days");
        screen.OpenPastDay("Monday, December 21");
        var scroller = screen.Shown<TextBlock>().First(t => t.Name == "Title").FindAncestorOfType<ScrollViewer>()!;
        screen.Press(PhysicalKey.End);
        Assert.True(scroller.Offset.Y > 0);

        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Previous day", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);

        Assert.Equal("Sunday, December 20", screen.PastDate);
        Assert.Equal(0, scroller.Offset.Y);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void At_the_smallest_window_size_everything_is_inside_the_window_width(bool longNames)
    {
        if (longNames)
        {
            SeedLongNamesThenNothing();
        }
        else
        {
            SeedNineDays();
        }

        var screen = Start(width: 360, height: 400);
        AssertInsideTheWindow(screen);

        screen.Click("Past days");
        AssertInsideTheWindow(screen);

        screen.OpenPastDay(longNames ? "Saturday, December 19" : "Wednesday, December 16");
        AssertInsideTheWindow(screen);
    }

    [AvaloniaTheory]
    [InlineData("Light", 0xFAF7F5, 0xFFFFFF)]
    [InlineData("Dark", 0x1C1917, 0x272220)]
    public void The_past_days_follow_the_light_or_dark_theme(string theme, int windowColour, int sectionColour)
    {
        SeedNineDays();
        var screen = Start();
        screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        screen.Click("Past days");
        AssertColours(screen, windowColour, sectionColour);

        screen.OpenPastDay("Monday, December 21");
        AssertColours(screen, windowColour, sectionColour);
    }

    // The outline is drawn for a control that got the focus from the keyboard.
    private static bool HasFocusOutline(Screen screen) => screen.Focused!.Classes.Contains(":focus-visible");

    private static void AssertColours(Screen screen, int windowColour, int sectionColour)
    {
        var frame = Screenshots.Capture(screen);
        var section = screen.Shown<Border>().First(b => b.Classes.Contains("section"));
        var inSection = section.TranslatePoint(new Point(section.Bounds.Width / 2, 4), screen.Window)!.Value;
        Assert.Equal(windowColour, Screenshots.ColourAt(frame, 3, 3));
        Assert.Equal(sectionColour, Screenshots.ColourAt(frame, (int)inSection.X, (int)inSection.Y));
    }

    private static void AssertInsideTheWindow(Screen screen)
    {
        screen.Settle();
        var width = screen.Window.ClientSize.Width;
        Assert.Equal(360, width);
        var controls = screen.Shown<Button>().Cast<Control>().Concat(screen.Shown<TextBlock>()).ToList();
        Assert.NotEmpty(controls);
        foreach (var control in controls)
        {
            var left = control.TranslatePoint(default, screen.Window)!.Value.X;
            Assert.True(left >= 0 && left + control.Bounds.Width <= width, $"{control.GetType().Name} \"{Screen.SpokenName(control)}\" spans {left} to {left + control.Bounds.Width}.");
        }
    }
}
