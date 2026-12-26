using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Roma.Core.Days;
using Xunit;

namespace Roma.App.Tests;

/// <summary>The day list without a mouse, with a screen reader, in both themes and at the smallest window size.</summary>
public sealed class DayListKeyboardTests : ScreenTest
{
    private const RawInputModifiers Shift = RawInputModifiers.Shift;

    [AvaloniaFact]
    public void The_whole_list_can_be_used_with_the_keyboard_alone()
    {
        var screen = Start();

        // The first Tab lands on the way to the past days, the next on the only field of an empty list.
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Past days", screen.FocusedName);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("New section name", screen.FocusedName);
        screen.Type("Home");
        screen.Press(PhysicalKey.Enter);
        screen.Type("Work");
        screen.Press(PhysicalKey.Enter);

        // Back up to Work's add row: Add, every day, then the text box.
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Add item to Work", screen.FocusedName);
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Repeat the new item in Work every day", screen.FocusedName);
        screen.Press(PhysicalKey.Space);
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("New item in Work", screen.FocusedName);
        screen.Type("Inbox to zero");
        screen.Press(PhysicalKey.Enter);
        screen.Type("Reply to Sam");
        screen.Press(PhysicalKey.Enter);
        Assert.Equal(["[ ] Inbox to zero | every day", "[ ] Reply to Sam"], screen.Items("Work"));

        // Up to the last row: its Delete button, its title, which opens the timer, then its check box. Space checks it.
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Delete Reply to Sam", screen.FocusedName);
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Timer for Reply to Sam", screen.FocusedName);
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Reply to Sam", screen.FocusedName);
        screen.Press(PhysicalKey.Space);
        Assert.Equal(["[ ] Inbox to zero | every day", "[x] Reply to Sam"], screen.Items("Work"));

        // Up to the routine item's Delete button. Enter asks, and Enter on the first answer removes it from today.
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Delete Inbox to zero", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Remove Inbox to zero from today only", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal(["[x] Reply to Sam"], screen.Items("Work"));
        Assert.Equal("Reply to Sam", screen.FocusedName);

        // Up to the section header: delete, Rename, move down (Work is last, so it is skipped), move up, collapse.
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Delete the section Work", screen.FocusedName);
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Rename Work", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        screen.Type("Day job");
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Rename Day job", screen.FocusedName);
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Move Day job up", screen.FocusedName);
        screen.Press(PhysicalKey.Space);
        Assert.Equal(["Day job 1/1", "Home 0/0"], screen.Sections);
        Assert.Equal("Move Day job down", screen.FocusedName);
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Collapse Day job, 1 of 1 done", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Expand Day job, 1 of 1 done", screen.FocusedName);
        Assert.Empty(screen.Items("Day job"));

        Assert.Equal(["Day job", "Home"], SavedSections());
        Assert.Equal(["[x] Reply to Sam"], SavedItems("Day job"));
    }

    [AvaloniaFact]
    public void Every_control_has_a_name_for_screen_readers_and_no_two_share_one()
    {
        SeedBusyDay();
        var screen = Start();
        screen.Click("Delete Stretch");
        screen.Click("Rename Work");

        // A check box is a kind of button, so this finds both.
        var controls = screen.Shown<Button>().Cast<Control>().Concat(screen.Shown<TextBox>()).ToList();
        Assert.Contains(controls, c => c is CheckBox);
        var names = controls.Select(Screen.SpokenName).ToList();

        Assert.True(controls.Count > 20);
        Assert.DoesNotContain(names, string.IsNullOrWhiteSpace);
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [AvaloniaFact]
    public void An_items_tags_are_read_after_its_name()
    {
        SeedBusyDay();
        var screen = Start();

        Assert.Equal(
            "every day, 30 min, done 0 of the last 7 days",
            Avalonia.Automation.AutomationProperties.GetHelpText(screen.CheckBox("Practice guitar")));
        Assert.Equal("carried 3 days", Avalonia.Automation.AutomationProperties.GetHelpText(screen.CheckBox("Call the bank")));
        Assert.Null(Avalonia.Automation.AutomationProperties.GetHelpText(screen.CheckBox("Read chapter 3")));
    }

    [AvaloniaFact]
    public void The_window_cannot_be_made_smaller_than_the_list_needs()
    {
        var screen = Start();

        Assert.Equal(360, screen.Window.MinWidth);
        Assert.Equal(400, screen.Window.MinHeight);
    }

    [AvaloniaFact]
    public void At_the_smallest_window_size_every_control_is_fully_inside_the_window_width()
    {
        SeedBusyDay();
        var screen = Start(width: 360, height: 400);
        screen.Click("Delete Stretch");
        screen.Click("Rename Work");

        var width = screen.Window.ClientSize.Width;
        Assert.Equal(360, width);
        foreach (var control in screen.Shown<Button>().Cast<Control>().Concat(screen.Shown<TextBox>()).Concat(screen.Shown<TextBlock>()))
        {
            var left = control.TranslatePoint(default, screen.Window)!.Value.X;
            Assert.True(left >= 0 && left + control.Bounds.Width <= width, $"{control.GetType().Name} \"{Screen.SpokenName(control)}\" spans {left} to {left + control.Bounds.Width}.");
        }

        // Text boxes keep room to type in.
        Assert.All(screen.Shown<TextBox>(), box => Assert.True(box.Bounds.Width >= 120, $"{Screen.SpokenName(box)} is {box.Bounds.Width} wide."));
    }

    [AvaloniaFact]
    public void At_the_smallest_window_size_a_save_error_shows_below_a_scrolled_list()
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
        Sql("DROP TABLE OneOffItem");

        screen.Type("New item in Work", "Reply to Sam");
        screen.Press(PhysicalKey.Enter);

        var error = screen.Shown<TextBlock>().Single(t => t.Name == "SaveError");
        var scroller = screen.Shown<TextBlock>().First(t => t.Name == "Title").FindAncestorOfType<ScrollViewer>()!;
        var errorTop = error.TranslatePoint(default, screen.Window)!.Value.Y;
        var listTop = scroller.TranslatePoint(default, screen.Window)!.Value.Y;
        Assert.True(scroller.Offset.Y > 0, "The list is not scrolled.");
        Assert.True(error.Bounds.Height > 0 && errorTop + error.Bounds.Height <= screen.Window.ClientSize.Height, "The save error is outside the window.");
        Assert.True(listTop + scroller.Bounds.Height <= errorTop, "The save error covers the list.");
        Assert.True(scroller.Bounds.Height >= 200, $"The list is only {scroller.Bounds.Height} high.");
        Assert.StartsWith("Roma could not save your last change.", Screen.SpokenName(error));
        Assert.Equal("Assertive", Avalonia.Automation.AutomationProperties.GetLiveSetting(error).ToString());
    }

    [AvaloniaTheory]
    [InlineData("Light", 0xFAF7F5, 0xFFFFFF)]
    [InlineData("Dark", 0x1C1917, 0x272220)]
    public void The_list_follows_the_light_or_dark_theme(string theme, int windowColour, int sectionColour)
    {
        SeedBusyDay();
        var screen = Start();

        screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        screen.Settle();
        var frame = Screenshots.Capture(screen);

        var section = screen.Shown<Border>().First(b => b.Classes.Contains("section"));
        var inSection = section.TranslatePoint(new Point(section.Bounds.Width / 2, 4), screen.Window)!.Value;
        Assert.Equal(windowColour, Screenshots.ColourAt(frame, 3, 3));
        Assert.Equal(sectionColour, Screenshots.ColourAt(frame, (int)inSection.X, (int)inSection.Y));
    }

    private void SeedBusyDay()
    {
        Seed(list =>
        {
            var personal = list.AddSection("Personal").Id;
            list.AddRoutineItem(Dec22, personal, "Practice guitar", TimerSetup.Countdown(30));
            list.AddRoutineItem(Dec22, personal, "Stretch");
            list.AddOneOffItem(Dec22, personal, "Call the bank");
            var work = list.AddSection("Work").Id;
            list.AddOneOffItem(Dec22, work, "Write the release notes for the December update and send them round", TimerSetup.FocusRounds(50, 10, 2));
            list.AddSection("A section with a long name that has to wrap at the smallest size");
        });
        Clock.Advance(TimeSpan.FromDays(3));
        Seed(list =>
        {
            var chapter = list.AddOneOffItem(Dec22.AddDays(3), list.Sections.Single(s => s.Name == "Personal").Id, "Read chapter 3");
            list.SetDone(Dec22.AddDays(3), ItemKind.OneOff, chapter.Id, true);
        });
    }
}
