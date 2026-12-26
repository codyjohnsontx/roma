using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.App.Tests;

/// <summary>Deleting a section through the window: the question, where the items go, and what reached the database file.</summary>
public sealed class SectionDeleteTests : ScreenTest
{
    private const RawInputModifiers Shift = RawInputModifiers.Shift;

    /// <summary>Work with two items, Home with one, and Errands without any.</summary>
    private void SeedDay() => Seed(list =>
    {
        var work = list.AddSection("Work").Id;
        list.AddRoutineItem(Dec22, work, "Inbox to zero", TimerSetup.Countdown(15));
        list.AddOneOffItem(Dec22, work, "Write report");
        list.AddOneOffItem(Dec22, list.AddSection("Home").Id, "Water the plants");
        list.AddSection("Errands");
    });

    /// <summary>Marks a section as deleted the way another computer's delete arrives: its items still point to it.</summary>
    private void DeleteBehindTheItems(string section) => Sql($"UPDATE Section SET IsDeleted = 1 WHERE Name = '{section}'");

    [AvaloniaFact]
    public void An_empty_section_is_deleted_after_one_answer()
    {
        SeedDay();
        var screen = Start();

        screen.Click("Delete the section Errands");

        Assert.Equal(["Delete the section \u201cErrands\u201d? It has no items."], screen.SectionQuestions);
        Assert.Equal(["Work 0/2", "Home 0/1", "Errands 0/0"], screen.Sections);
        Assert.Equal(["Work", "Home", "Errands"], SavedSections());

        screen.Click("Yes, delete the section Errands");

        Assert.Equal(["Work 0/2", "Home 0/1"], screen.Sections);
        Assert.Empty(screen.SectionQuestions);
        Assert.Equal(["Work", "Home"], SavedSections());
        Assert.Null(screen.SaveError);
    }

    [AvaloniaFact]
    public void Cancel_and_Escape_keep_the_section()
    {
        SeedDay();
        var screen = Start();

        screen.Click("Delete the section Work");
        screen.Click("Keep the section Work");
        Assert.Empty(screen.SectionQuestions);
        Assert.Equal("Delete the section Work", screen.FocusedName);

        screen.Click("Delete the section Work");
        screen.Press(PhysicalKey.Escape);
        Assert.Empty(screen.SectionQuestions);
        Assert.Equal("Delete the section Work", screen.FocusedName);

        Assert.Equal(["Work 0/2", "Home 0/1", "Errands 0/0"], screen.Sections);
        Assert.Equal(["Work", "Home", "Errands"], SavedSections());
    }

    [AvaloniaFact]
    public void A_section_with_items_asks_where_they_go_and_moves_them_after_the_items_there()
    {
        SeedDay();
        var screen = Start();

        screen.Click("Delete the section Work");

        Assert.Equal(["Delete the section \u201cWork\u201d? Its 2 items move to the section you choose."], screen.SectionQuestions);
        Assert.Equal(["Move to Home", "Move to Errands"], screen.Shown<Button>().Where(b => b.Name == "MoveTo").Select(b => ((TextBlock)b.Content!).Text));
        Assert.False(screen.Has<Button>("Yes, delete the section Work"));

        screen.Click("Move the items of Work to Home and delete Work");

        Assert.Equal(["Home 0/3", "Errands 0/0"], screen.Sections);
        Assert.Equal(["[ ] Water the plants", "[ ] Inbox to zero | every day | 15 min", "[ ] Write report"], screen.Items("Home"));
        Assert.Equal("0 of 3 done", screen.Progress);
        Assert.Equal(["Home", "Errands"], SavedSections());
        Assert.Equal(["[ ] Water the plants", "[ ] Inbox to zero (every day)", "[ ] Write report"], SavedItems("Home"));

        // A restart reads the same list, and a new item still goes last.
        screen = Start();
        Assert.Equal(["[ ] Water the plants", "[ ] Inbox to zero | every day | 15 min", "[ ] Write report"], screen.Items("Home"));
        screen.Type("New item in Home", "Buy milk");
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("[ ] Buy milk", screen.Items("Home")[^1]);
    }

    [AvaloniaFact]
    public void The_question_counts_the_items_that_todays_list_does_not_show()
    {
        Seed(list =>
        {
            var work = list.AddSection("Work").Id;
            list.AddSection("Home");
            var errands = list.AddSection("Errands").Id;
            list.AddOneOffItem(Dec22, work, "Write report");
            list.SetDone(Dec22, ItemKind.OneOff, list.AddOneOffItem(Dec22, work, "Done yesterday").Id, true);
            list.AddRoutineItem(Dec22, work, "Stopped");
            list.SetDone(Dec22, ItemKind.OneOff, list.AddOneOffItem(Dec22, errands, "Post the letter").Id, true);
        });
        Clock.Advance(TimeSpan.FromDays(1));
        Seed(list => list.StopRepeating(Dec22.AddDays(1), list.RoutineItems.Single().Id));
        var screen = Start();
        Assert.Equal(["Work 0/1", "Home 0/0", "Errands 0/0"], screen.Sections);

        screen.Click("Delete the section Work");
        screen.Click("Delete the section Errands");

        Assert.Equal(
            [
                "Delete the section \u201cWork\u201d? Its 3 items move to the section you choose. 2 of them are not on today\u2019s list.",
                "Delete the section \u201cErrands\u201d? Its 1 item moves to the section you choose. It is not on today\u2019s list.",
            ],
            screen.SectionQuestions);

        // The section that looks empty keeps an item of yesterday, which moves with it.
        screen.Click("Move the items of Errands to Home and delete Errands");
        screen.Click("Move the items of Work to Home and delete Work");

        Assert.Equal(["Home 0/1"], screen.Sections);
        Assert.Equal(["[ ] Write report | carried from yesterday"], screen.Items("Home"));
        Assert.Equal(["Post the letter", "Write report", "Done yesterday", "Stopped"], SavedChecklist().GetDay(Dec22).Sections.Single().Items.Select(i => i.Title));
    }

    [AvaloniaFact]
    public void The_only_section_with_items_is_deleted_once_a_new_one_is_named_for_them()
    {
        Seed(list => list.AddOneOffItem(Dec22, list.AddSection("Work").Id, "Write report"));
        var screen = Start();

        screen.Click("Delete the section Work");

        Assert.Equal(
            ["Delete the section \u201cWork\u201d? Its 1 item needs a section and there is no other one, so name a new one for it."],
            screen.SectionQuestions);
        Assert.False(screen.Has<Button>("Yes, delete the section Work"));

        // A blank name deletes nothing.
        screen.Click("Move the items of Work to the new section and delete Work");
        Assert.Equal(["Work 0/1"], screen.Sections);
        Assert.Equal(["Work"], SavedSections());

        screen.Type("Name of the new section for the items of Work", "Office");
        screen.Press(PhysicalKey.Enter);

        Assert.Equal(["Office 0/1"], screen.Sections);
        Assert.Equal(["[ ] Write report"], screen.Items("Office"));
        Assert.Empty(screen.SectionQuestions);
        Assert.Equal(["Office"], SavedSections());
        Assert.Equal(["[ ] Write report"], SavedItems("Office"));
        Assert.Equal("Collapse Office, 0 of 1 done", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Deleting_the_last_section_leaves_an_empty_list()
    {
        Seed(list => list.AddSection("Work"));
        var screen = Start();

        screen.Click("Delete the section Work");
        screen.Click("Yes, delete the section Work");

        Assert.Empty(screen.Sections);
        Assert.Equal("New section name", screen.FocusedName);
        Assert.Empty(SavedSections());
        Assert.Empty(Start().Sections);
    }

    [AvaloniaFact]
    public void A_timer_on_an_item_that_moves_goes_on()
    {
        SeedDay();
        var screen = Start();
        screen.Click("Timer for Inbox to zero");
        screen.Click("Start the timer for Inbox to zero");
        Pass(screen, TimeSpan.FromMinutes(5));
        var timer = SavedTimers().Single();

        screen.Click("Delete the section Work");
        screen.Click("Move the items of Work to Home and delete Work");

        Assert.Equal("Inbox to zero | Countdown | 10:00", screen.TimerBar);
        Assert.Equal("every day, 15 min, timer on, done 0 of the last 7 days", Avalonia.Automation.AutomationProperties.GetHelpText(screen.CheckBox("Inbox to zero")));
        Assert.Equal(timer, SavedTimers().Single());
        Assert.Empty(SavedTime());

        // It finishes as it would have, and checks the item where it is now.
        Pass(screen, TimeSpan.FromMinutes(10));
        Assert.Null(screen.TimerBar);
        Assert.Equal(["[ ] Water the plants", "[x] Inbox to zero | every day | 15 min", "[ ] Write report"], screen.Items("Home"));
        Assert.Equal(["Inbox to zero: 900 (finished)"], SavedTime());
        Assert.Equal("1 of 7 days, 15m", screen.Streak("Inbox to zero"));
    }

    [AvaloniaFact]
    public void The_section_and_its_items_are_saved_together_or_not_at_all()
    {
        SeedDay();
        var screen = Start();
        Sql("CREATE TRIGGER RefuseSection BEFORE UPDATE ON Section BEGIN SELECT RAISE(ABORT, 'refused by the test'); END");

        screen.Click("Delete the section Work");
        screen.Click("Move the items of Work to Home and delete Work");

        Assert.StartsWith("Roma could not save your last change.", screen.SaveError);
        Assert.Equal(["Work", "Home", "Errands"], SavedSections());
        Assert.Equal(["[ ] Inbox to zero (every day)", "[ ] Write report"], SavedItems("Work"));
        Assert.Equal(["[ ] Water the plants"], SavedItems("Home"));

        // The next change saves both.
        Sql("DROP TRIGGER RefuseSection");
        screen.Click<CheckBox>("Write report");
        Assert.Null(screen.SaveError);
        Assert.Equal(["Home", "Errands"], SavedSections());
        Assert.Equal(["[ ] Water the plants", "[ ] Inbox to zero (every day)", "[x] Write report"], SavedItems("Home"));
    }

    [AvaloniaFact]
    public void Items_whose_section_is_gone_show_first_and_move_to_the_section_that_is_chosen()
    {
        SeedDay();
        DeleteBehindTheItems("Work");
        var screen = Start();

        Assert.Equal(["No section 0/2", "Home 0/1", "Errands 0/0"], screen.Sections);
        Assert.Equal(["[ ] Inbox to zero | every day | 15 min", "[ ] Write report"], screen.Items("No section"));
        Assert.Equal("0 of 3 done", screen.Progress);
        Assert.Equal(["2 items lost their section, because it was deleted. Choose the section they move to."], screen.SectionQuestions);
        // It is no section: nothing to rename, move, delete or add to, and its question cannot be closed.
        foreach (var name in new[] { "Rename No section", "Move No section up", "Move No section down", "Delete the section No section", "Keep the section No section", "Add item to No section" })
        {
            Assert.False(screen.Has<Button>(name), name);
        }

        Assert.False(screen.Has<TextBox>("New item in No section"));
        // The first real section is first among the sections.
        Assert.False(screen.Button("Move Home up").IsEnabled);
        Assert.Equal(["Move to Home", "Move to Errands"], screen.Shown<Button>().Where(b => b.Name == "MoveTo").Select(b => ((TextBlock)b.Content!).Text));

        // Its items work like any others.
        screen.Click<CheckBox>("Write report");
        Assert.Equal(["[ ] Inbox to zero | every day | 15 min", "[x] Write report"], screen.Items("No section"));

        screen.Click("Move the items without a section to Errands");

        Assert.Equal(["Home 0/1", "Errands 1/2"], screen.Sections);
        Assert.Equal(["[ ] Inbox to zero | every day | 15 min", "[x] Write report"], screen.Items("Errands"));
        Assert.Empty(screen.SectionQuestions);
        Assert.Equal("Collapse Errands, 1 of 2 done", screen.FocusedName);
        Assert.Equal(["Home", "Errands"], Saved().Sections.Select(s => s.Name));
        Assert.Equal(["[ ] Inbox to zero (every day)", "[x] Write report"], SavedItems("Errands"));
    }

    [AvaloniaFact]
    public void Deleting_the_last_item_without_a_section_moves_the_focus_to_the_next_section()
    {
        SeedDay();
        DeleteBehindTheItems("Home");
        var screen = Start();
        Assert.Equal(["No section 0/1", "Work 0/2", "Errands 0/0"], screen.Sections);

        screen.Button("Delete Water the plants").Focus(NavigationMethod.Tab);
        screen.Press(PhysicalKey.Enter);

        Assert.Equal(["Work 0/2", "Errands 0/0"], screen.Sections);
        Assert.Equal("Collapse Work, 0 of 2 done", screen.FocusedName);
    }

    [AvaloniaFact]
    public void With_no_section_left_the_items_without_one_go_into_a_new_one()
    {
        Seed(list => list.AddOneOffItem(Dec22, list.AddSection("Work").Id, "Write report"));
        DeleteBehindTheItems("Work");
        var screen = Start();

        Assert.Equal(["No section 0/1"], screen.Sections);
        Assert.Equal(["1 item lost its section, because it was deleted. There is no section left, so name a new one for it."], screen.SectionQuestions);

        screen.Type("Name of the new section for the items without a section", "Office");
        screen.Click("Move the items without a section to the new section");

        Assert.Equal(["Office 0/1"], screen.Sections);
        Assert.Equal(["[ ] Write report"], SavedItems("Office"));
    }

    [AvaloniaFact]
    public void A_new_section_gives_the_items_without_one_a_place_to_move_to()
    {
        Seed(list => list.AddOneOffItem(Dec22, list.AddSection("Work").Id, "Write report"));
        DeleteBehindTheItems("Work");
        var screen = Start();

        screen.Type("New section name", "Office");
        screen.Press(PhysicalKey.Enter);

        Assert.Equal(["No section 0/1", "Office 0/0"], screen.Sections);
        Assert.Equal(["1 item lost its section, because it was deleted. Choose the section it moves to."], screen.SectionQuestions);
        screen.Click("Move the items without a section to Office");
        Assert.Equal(["Office 0/1"], screen.Sections);
    }

    [AvaloniaFact]
    public void A_section_is_deleted_with_the_keyboard_alone()
    {
        SeedDay();
        var screen = Start();

        // From the first item of Home back to its header: the delete button comes after Rename.
        screen.CheckBox("Water the plants").Focus(NavigationMethod.Tab);
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Delete the section Home", screen.FocusedName);
        Assert.True(screen.HasFocusOutline);
        screen.Press(PhysicalKey.Tab, Shift);
        Assert.Equal("Rename Home", screen.FocusedName);
        screen.Press(PhysicalKey.Tab);

        // Enter asks, and the focus is on the first answer. Tab goes through the answers to Cancel.
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Move the items of Home to Work and delete Home", screen.FocusedName);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Move the items of Home to Errands and delete Home", screen.FocusedName);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Keep the section Home", screen.FocusedName);

        // Escape closes the question and goes back to the button that opened it.
        screen.Press(PhysicalKey.Escape);
        Assert.Equal("Delete the section Home", screen.FocusedName);
        Assert.Empty(screen.SectionQuestions);

        // Enter on an answer moves the items, and the focus goes to the section that took them.
        screen.Press(PhysicalKey.Enter);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal(["Work 0/3", "Errands 0/0"], screen.Sections);
        Assert.Equal("Collapse Work, 0 of 3 done", screen.FocusedName);

        // An empty section: Enter asks, Enter answers, and the focus goes to the section that took its place.
        screen.Button("Delete the section Errands").Focus(NavigationMethod.Tab);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Yes, delete the section Errands", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal(["Work 0/3"], screen.Sections);
        Assert.Equal("Collapse Work, 0 of 3 done", screen.FocusedName);
        Assert.Equal(["Work"], SavedSections());
    }

    [AvaloniaTheory]
    [InlineData(600)]
    [InlineData(360)]
    public void Every_control_of_the_questions_has_its_own_name_and_fits_the_window(int width)
    {
        SeedLongNames();
        DeleteBehindTheItems("Gone");
        var screen = Start(width, 400);
        screen.Click("Delete the section Personal");
        screen.Click("Delete the section Work");
        screen.Click("Delete the section A section with a long name that has to wrap at the smallest size");

        var controls = screen.Shown<Button>().Cast<Control>().Concat(screen.Shown<TextBox>()).ToList();
        var names = controls.Select(Screen.SpokenName).ToList();
        Assert.Equal(4, screen.SectionQuestions.Count);
        Assert.Contains("Yes, delete the section Work", names);
        Assert.DoesNotContain(names, string.IsNullOrWhiteSpace);
        Assert.Equal(names.Count, names.Distinct().Count());
        // The question is read out when it opens.
        Assert.All(
            screen.Shown<TextBlock>().Where(t => t.Name == "SectionQuestion"),
            question => Assert.Equal("Polite", Avalonia.Automation.AutomationProperties.GetLiveSetting(question).ToString()));

        Assert.Equal(width, screen.Window.ClientSize.Width);
        foreach (var control in controls.Concat(screen.Shown<TextBlock>()))
        {
            var left = control.TranslatePoint(default, screen.Window)!.Value.X;
            Assert.True(left >= 0 && left + control.Bounds.Width <= width, $"{control.GetType().Name} \"{Screen.SpokenName(control)}\" spans {left} to {left + control.Bounds.Width}.");
        }
    }

    [AvaloniaFact]
    public void The_only_sections_question_has_names_and_fits_the_smallest_window()
    {
        Seed(list => list.AddOneOffItem(Dec22, list.AddSection("A section with a long name that has to wrap at the smallest size").Id, "Write report"));
        var screen = Start(360, 400);
        screen.Click("Delete the section A section with a long name that has to wrap at the smallest size");

        var controls = screen.Shown<Button>().Cast<Control>().Concat(screen.Shown<TextBox>()).ToList();
        var names = controls.Select(Screen.SpokenName).ToList();
        Assert.Contains("Name of the new section for the items of A section with a long name that has to wrap at the smallest size", names);
        Assert.Equal(names.Count, names.Distinct().Count());
        foreach (var control in controls.Concat(screen.Shown<TextBlock>()))
        {
            var left = control.TranslatePoint(default, screen.Window)!.Value.X;
            Assert.True(left >= 0 && left + control.Bounds.Width <= 360, $"{control.GetType().Name} \"{Screen.SpokenName(control)}\" spans {left} to {left + control.Bounds.Width}.");
        }

        Assert.True(screen.TextBox("Name of the new section for the items of A section with a long name that has to wrap at the smallest size").Bounds.Width >= 120);
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 760)]
    [InlineData("Dark", 600, 760)]
    [InlineData("Light", 360, 760)]
    [InlineData("Dark", 360, 400)]
    public void The_questions_are_drawn(string theme, int width, int height)
    {
        SeedLongNames();
        var screen = Start(theme, width, height);
        screen.Click("Delete the section Personal");
        // In the smallest window the second question would scroll the date out of sight.
        if (height > 400)
        {
            screen.Click("Delete the section Work");
        }

        AssertDrawn(screen, $"section-delete-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 560)]
    [InlineData("Dark", 600, 560)]
    [InlineData("Light", 360, 560)]
    public void The_items_without_a_section_are_drawn(string theme, int width, int height)
    {
        SeedLongNames();
        DeleteBehindTheItems("Gone");
        var screen = Start(theme, width, height);

        AssertDrawn(screen, $"no-section-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 400)]
    [InlineData("Light", 360, 400)]
    public void The_only_sections_question_is_drawn(string theme, int width, int height)
    {
        Seed(list =>
        {
            var work = list.AddSection("Work").Id;
            list.AddOneOffItem(Dec22, work, "Write report");
            list.AddRoutineItem(Dec22, work, "Inbox to zero", TimerSetup.Countdown(15));
        });
        var screen = Start(theme, width, height);
        screen.Click("Delete the section Work");
        screen.Type("Offi");

        AssertDrawn(screen, $"section-replace-{theme.ToLowerInvariant()}-{width}x{height}");
    }

    private Screen Start(string theme, int width, int height)
    {
        var screen = Start(width, height);
        screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        return screen;
    }

    private static void AssertDrawn(Screen screen, string name) =>
        Screenshots.AssertDrawn(screen, screen.Shown<TextBlock>().Single(t => t.Name == "Date"), name);

    /// <summary>Personal with three items, an empty Work, a section with a long name, and Gone with two items.</summary>
    private void SeedLongNames() => Seed(list =>
    {
        var personal = list.AddSection("Personal").Id;
        list.AddRoutineItem(Dec22, personal, "Practice guitar", TimerSetup.Countdown(30));
        list.AddRoutineItem(Dec22, personal, "Stretch");
        list.AddOneOffItem(Dec22, personal, "Call the bank");
        list.AddSection("Work");
        list.AddSection("A section with a long name that has to wrap at the smallest size");
        var gone = list.AddSection("Gone").Id;
        list.AddOneOffItem(Dec22, gone, "Buy milk");
        list.AddRoutineItem(Dec22, gone, "Walk", TimerSetup.Countdown(20));
    });
}
