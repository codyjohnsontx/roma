using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Roma.Core.Days;
using Xunit;

namespace Roma.App.Tests;

/// <summary>Each action of the day list, done through the window, and that it reached the database file.</summary>
public sealed class DayListTests : ScreenTest
{
    private void SeedMockupDay() => Seed(list =>
    {
        var personal = list.AddSection("Personal").Id;
        var work = list.AddSection("Work").Id;
        var study = list.AddSection("Study").Id;
        list.AddRoutineItem(Dec22, personal, "Practice guitar", TimerSetup.Countdown(30));
        list.AddRoutineItem(Dec22, personal, "Stretch");
        list.AddOneOffItem(Dec22, personal, "Call the bank");
        list.AddRoutineItem(Dec22, work, "Inbox to zero", TimerSetup.Countdown(15));
        list.AddOneOffItem(Dec22, work, "Write release notes", TimerSetup.FocusRounds(50, 10, 2));
        list.AddRoutineItem(Dec22, study, "Study C# async", TimerSetup.FocusRounds(25, 5));
        var chapter = list.AddOneOffItem(Dec22, study, "Read chapter 3");
        list.SetDone(Dec22, ItemKind.OneOff, chapter.Id, true);
    });

    /// <summary>A second copy of Roma checks "Call the bank" off on Tuesday.</summary>
    private void CheckOffTheBankInASecondCopy() => Seed(list =>
        list.SetDone(Dec22, ItemKind.OneOff, list.OneOffItems.Single(i => i.Title == "Call the bank").Id, true));

    private void AssertTheBankWasDoneOnTuesday() =>
        Assert.Contains(SavedChecklist().GetDay(Dec22).Sections.Single(s => s.Name == "Personal").Items, i => i.Title == "Call the bank" && i.IsDone);

    [AvaloniaFact]
    public void A_new_database_shows_today_and_a_place_to_add_the_first_section()
    {
        var screen = Start();

        Assert.Equal("Tuesday, December 22", screen.Date);
        Assert.Equal("", screen.Progress);
        Assert.Empty(screen.Sections);
        Assert.True(screen.Has<TextBox>("New section name"));
        Assert.True(screen.Has<Button>("Add section"));
    }

    [AvaloniaFact]
    public void The_list_shows_the_date_progress_sections_and_items()
    {
        SeedMockupDay();

        var screen = Start();

        Assert.Equal("Tuesday, December 22", screen.Date);
        Assert.Equal("1 of 7 done", screen.Progress);
        Assert.Equal(["Personal 0/3", "Work 0/2", "Study 1/2"], screen.Sections);
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day", "[ ] Call the bank"], screen.Items("Personal"));
        Assert.Equal(["[ ] Inbox to zero | every day | 15 min", "[ ] Write release notes | 2 x 50/10"], screen.Items("Work"));
        Assert.Equal(["[ ] Study C# async | every day | 4 x 25/5", "[x] Read chapter 3"], screen.Items("Study"));
    }

    [AvaloniaFact]
    public void Typing_a_name_and_pressing_Enter_adds_a_section()
    {
        var screen = Start();

        screen.Type("New section name", "Work");
        screen.Press(PhysicalKey.Enter);
        screen.Type("Home");
        screen.Press(PhysicalKey.Enter);

        Assert.Equal(["Work 0/0", "Home 0/0"], screen.Sections);
        Assert.Equal("", screen.TextBox("New section name").Text);
        Assert.Equal(["Work", "Home"], SavedSections());
    }

    [AvaloniaFact]
    public void The_Add_section_button_adds_a_section_and_leaves_the_field_ready_for_the_next()
    {
        var screen = Start();

        screen.Type("New section name", "  Work  ");
        screen.Click("Add section");

        Assert.Equal(["Work 0/0"], screen.Sections);
        Assert.Equal("New section name", screen.FocusedName);
        Assert.Equal(["Work"], SavedSections());
    }

    [AvaloniaFact]
    public void A_blank_section_name_adds_nothing()
    {
        var screen = Start();

        screen.Click("Add section");
        screen.Type("New section name", "   ");
        screen.Press(PhysicalKey.Enter);

        Assert.Empty(screen.Sections);
        Assert.Empty(SavedSections());
    }

    [AvaloniaFact]
    public void Rename_opens_the_name_for_editing_and_Enter_saves_it()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click("Rename Work");
        Assert.Equal("New name for Work", screen.FocusedName);
        // The old name is selected, so typing replaces it.
        screen.Type("Day job");
        screen.Press(PhysicalKey.Enter);

        Assert.Equal(["Personal 0/3", "Day job 0/2", "Study 1/2"], screen.Sections);
        Assert.Equal("Rename Day job", screen.FocusedName);
        Assert.Equal(["Personal", "Day job", "Study"], SavedSections());
    }

    [AvaloniaFact]
    public void The_Save_button_saves_a_new_section_name()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click("Rename Study");
        screen.Type("Reading");
        screen.Click("Save the name");

        Assert.Equal(["Personal 0/3", "Work 0/2", "Reading 1/2"], screen.Sections);
        Assert.Equal(["Personal", "Work", "Reading"], SavedSections());
    }

    [AvaloniaFact]
    public void Escape_or_Cancel_leaves_the_section_name_as_it_was()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click("Rename Work");
        screen.Type("Day job");
        screen.Press(PhysicalKey.Escape);
        Assert.Equal("Rename Work", screen.FocusedName);
        screen.Click("Rename Work");
        screen.Type("Day job");
        screen.Click("Cancel renaming");

        Assert.Equal(["Personal 0/3", "Work 0/2", "Study 1/2"], screen.Sections);
        Assert.Equal(["Personal", "Work", "Study"], SavedSections());
    }

    [AvaloniaFact]
    public void A_blank_new_name_is_not_saved_and_the_name_stays_open()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click("Rename Work");
        screen.Press(PhysicalKey.Backspace);
        screen.Press(PhysicalKey.Enter);

        Assert.Equal("New name for Work", screen.FocusedName);
        Assert.Equal(["Personal", "Work", "Study"], SavedSections());
    }

    [AvaloniaFact]
    public void Move_up_and_move_down_reorder_the_sections()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click("Move Study up");
        Assert.Equal(["Personal 0/3", "Study 1/2", "Work 0/2"], screen.Sections);
        Assert.Equal(["Personal", "Study", "Work"], SavedSections());
        Assert.Equal("Move Study up", screen.FocusedName);

        screen.Click("Move Personal down");
        Assert.Equal(["Study 1/2", "Personal 0/3", "Work 0/2"], screen.Sections);
        Assert.Equal(["Study", "Personal", "Work"], SavedSections());
        Assert.Equal("Move Personal down", screen.FocusedName);
    }

    [AvaloniaFact]
    public void The_first_section_cannot_move_up_and_the_last_cannot_move_down()
    {
        SeedMockupDay();
        var screen = Start();

        Assert.False(screen.Button("Move Personal up").IsEnabled);
        Assert.True(screen.Button("Move Personal down").IsEnabled);
        Assert.True(screen.Button("Move Work up").IsEnabled);
        Assert.True(screen.Button("Move Work down").IsEnabled);
        Assert.True(screen.Button("Move Study up").IsEnabled);
        Assert.False(screen.Button("Move Study down").IsEnabled);

        // Moving to the end disables the button that was used, so the focus goes to the one that still works.
        screen.Click("Move Work down");
        Assert.Equal("Move Work up", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Collapsing_a_section_hides_its_rows_and_is_remembered_on_this_computer()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click("Collapse Personal, 0 of 3 done");

        Assert.Empty(screen.Items("Personal"));
        Assert.False(screen.Has<TextBox>("New item in Personal"));
        Assert.Equal(["Personal 0/3", "Work 0/2", "Study 1/2"], screen.Sections);
        Assert.Equal(2, screen.Items("Work").Count);

        screen = Start();
        Assert.Empty(screen.Items("Personal"));

        screen.Click("Expand Personal, 0 of 3 done");
        Assert.Equal(3, screen.Items("Personal").Count);
        screen = Start();
        Assert.Equal(3, screen.Items("Personal").Count);
    }

    [AvaloniaFact]
    public void Typing_an_item_and_pressing_Enter_adds_it_for_today_only()
    {
        Seed(list => list.AddSection("Work"));
        var screen = Start();

        screen.Type("New item in Work", "Write release notes");
        screen.Press(PhysicalKey.Enter);
        screen.Type("Reply to Sam");
        screen.Press(PhysicalKey.Enter);

        Assert.Equal(["[ ] Write release notes", "[ ] Reply to Sam"], screen.Items("Work"));
        Assert.Equal("0 of 2 done", screen.Progress);
        Assert.Equal(["[ ] Write release notes", "[ ] Reply to Sam"], SavedItems("Work"));
    }

    [AvaloniaFact]
    public void The_every_day_box_makes_the_new_item_a_routine_item()
    {
        Seed(list => list.AddSection("Work"));
        var screen = Start();

        screen.Type("New item in Work", "Inbox to zero");
        screen.Click<CheckBox>("Repeat the new item in Work every day");
        screen.Click("Add item to Work");

        Assert.Equal(["[ ] Inbox to zero | every day"], screen.Items("Work"));
        Assert.Equal(["[ ] Inbox to zero (every day)"], SavedItems("Work"));
        // The add row is ready for the next item, which is for today only unless the box is checked again.
        Assert.Equal("New item in Work", screen.FocusedName);
        Assert.Equal("", screen.TextBox("New item in Work").Text);
        Assert.False(screen.CheckBox("Repeat the new item in Work every day").IsChecked);

        Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(["[ ] Inbox to zero (every day)"], SavedItems("Work"));
    }

    [AvaloniaFact]
    public void A_blank_item_adds_nothing()
    {
        Seed(list => list.AddSection("Work"));
        var screen = Start();

        screen.Click("Add item to Work");
        screen.Type("New item in Work", "  ");
        screen.Press(PhysicalKey.Enter);

        Assert.Empty(screen.Items("Work"));
        Assert.Empty(SavedItems("Work"));
    }

    [AvaloniaFact]
    public void Checking_and_unchecking_items_updates_the_counts_and_is_saved()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click<CheckBox>("Stretch");
        screen.Click<CheckBox>("Call the bank");

        Assert.Equal("3 of 7 done", screen.Progress);
        Assert.Equal(["Personal 2/3", "Work 0/2", "Study 1/2"], screen.Sections);
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[x] Stretch | every day", "[x] Call the bank"], screen.Items("Personal"));
        Assert.Equal(["[ ] Practice guitar (every day)", "[x] Stretch (every day)", "[x] Call the bank"], SavedItems("Personal"));

        screen.Click<CheckBox>("Stretch");
        screen.Click<CheckBox>("Read chapter 3");

        Assert.Equal("1 of 7 done", screen.Progress);
        Assert.Equal(["Personal 1/3", "Work 0/2", "Study 0/2"], screen.Sections);
        Assert.Equal(["[ ] Practice guitar (every day)", "[ ] Stretch (every day)", "[x] Call the bank"], SavedItems("Personal"));
        Assert.Equal(["[ ] Study C# async (every day)", "[ ] Read chapter 3"], SavedItems("Study"));
    }

    [AvaloniaFact]
    public void A_done_item_is_struck_through()
    {
        SeedMockupDay();
        var screen = Start();

        Assert.Contains("done", Title("Read chapter 3").Classes);
        Assert.DoesNotContain("done", Title("Stretch").Classes);
        screen.Click<CheckBox>("Stretch");
        Assert.Contains("done", Title("Stretch").Classes);

        TextBlock Title(string title) => screen.Shown<TextBlock>().Single(t => t.Name == "Title" && t.Text == title);
    }

    [AvaloniaFact]
    public void Deleting_a_one_off_item_removes_it_at_once()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click("Delete Call the bank");

        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day"], screen.Items("Personal"));
        Assert.Equal("1 of 6 done", screen.Progress);
        Assert.Equal(["[ ] Practice guitar (every day)", "[ ] Stretch (every day)"], SavedItems("Personal"));
        // The focus moves to the row that is now last, not out of the list.
        Assert.Equal("Stretch", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Deleting_a_routine_item_asks_first_and_changes_nothing_until_answered()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click("Delete Stretch");

        Assert.Contains("Remove \u201cStretch\u201d from today only, or stop it repeating?", screen.Texts);
        Assert.Equal("Remove Stretch from today only", screen.FocusedName);
        Assert.Equal(3, SavedItems("Personal").Count);
    }

    [AvaloniaFact]
    public void Today_only_removes_a_routine_item_from_today_and_it_comes_back_tomorrow()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click("Delete Stretch");
        screen.Click("Remove Stretch from today only");

        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Call the bank"], screen.Items("Personal"));
        Assert.Equal("1 of 6 done", screen.Progress);
        Assert.Equal(["[ ] Practice guitar (every day)", "[ ] Call the bank"], SavedItems("Personal"));
        Assert.Equal("Call the bank", screen.FocusedName);

        Clock.Advance(TimeSpan.FromDays(1));
        Assert.Contains("[ ] Stretch (every day)", SavedItems("Personal"));
    }

    [AvaloniaFact]
    public void Stop_repeating_removes_a_routine_item_from_today_and_every_later_day()
    {
        SeedMockupDay();
        Clock.Advance(TimeSpan.FromDays(1));
        var screen = Start();

        screen.Click("Delete Stretch");
        screen.Click("Stop repeating Stretch");

        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Call the bank | carried from yesterday"], screen.Items("Personal"));
        Assert.DoesNotContain("[ ] Stretch (every day)", SavedItems("Personal"));
        // Yesterday still shows it.
        Assert.Contains(SavedChecklist().GetDay(Dec22).Sections[0].Items, i => i.Title == "Stretch");

        Clock.Advance(TimeSpan.FromDays(1));
        Assert.DoesNotContain("[ ] Stretch (every day)", SavedItems("Personal"));
    }

    [AvaloniaFact]
    public void Cancel_or_Escape_keeps_the_routine_item()
    {
        SeedMockupDay();
        var screen = Start();

        screen.Click("Delete Stretch");
        screen.Click("Keep Stretch");
        Assert.Equal("Delete Stretch", screen.FocusedName);
        screen.Click("Delete Stretch");
        screen.Press(PhysicalKey.Escape);

        Assert.Equal("Delete Stretch", screen.FocusedName);
        Assert.Equal(3, screen.Items("Personal").Count);
        Assert.Equal(3, SavedItems("Personal").Count);
    }

    [AvaloniaFact]
    public void Deleting_the_last_item_of_a_section_moves_the_focus_to_its_add_row()
    {
        Seed(list => list.AddOneOffItem(Dec22, list.AddSection("Work").Id, "Reply to Sam"));
        var screen = Start();

        screen.Click("Delete Reply to Sam");

        Assert.Empty(screen.Items("Work"));
        Assert.Equal("New item in Work", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Removing_an_item_moves_the_focus_to_the_question_of_the_row_that_takes_its_place()
    {
        SeedMockupDay();
        var screen = Start();
        screen.Click("Delete Stretch");
        screen.Click("Delete Practice guitar");

        screen.Click("Remove Practice guitar from today only");

        // Stretch is still asking, so it shows its answers and no check box.
        Assert.Equal(["[ ] Call the bank"], screen.Items("Personal"));
        Assert.Equal("Remove Stretch from today only", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Tags_show_routine_items_carried_items_and_saved_timer_setups()
    {
        Seed(list =>
        {
            var work = list.AddSection("Work").Id;
            list.AddRoutineItem(Dec22, work, "Inbox to zero", TimerSetup.Countdown(15));
            list.AddOneOffItem(Dec22, work, "Old task", TimerSetup.FocusRounds(25, 5));
        });
        Clock.Advance(TimeSpan.FromDays(1));
        Seed(list => list.AddOneOffItem(Dec22.AddDays(1), list.Sections[0].Id, "Yesterday's task"));
        Clock.Advance(TimeSpan.FromDays(1));
        Seed(list => list.AddOneOffItem(Dec22.AddDays(2), list.Sections[0].Id, "Today's task"));

        var screen = Start();

        Assert.Equal(
            ["[ ] Inbox to zero | every day | 15 min", "[ ] Old task | carried 2 days | 4 x 25/5", "[ ] Yesterday's task | carried from yesterday", "[ ] Today's task"],
            screen.Items("Work"));
    }

    [AvaloniaFact]
    public void The_new_day_shows_at_4_AM_while_the_window_is_open()
    {
        SeedMockupDay();
        var screen = Start();
        screen.Click<CheckBox>("Stretch");
        screen.Click<CheckBox>("Call the bank");

        // 3:59 AM on Wednesday is still Tuesday.
        Clock.Advance(TimeSpan.FromHours(18) + TimeSpan.FromMinutes(59));
        screen.Settle();
        Assert.Equal("Tuesday, December 22", screen.Date);
        Assert.Equal("3 of 7 done", screen.Progress);

        Clock.Advance(TimeSpan.FromMinutes(1));
        screen.Settle();

        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Equal("0 of 5 done", screen.Progress);
        // Routine items are fresh, finished one-off items are gone and unfinished ones are carried over.
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day"], screen.Items("Personal"));
        Assert.Equal(["[ ] Inbox to zero | every day | 15 min", "[ ] Write release notes | carried from yesterday | 2 x 50/10"], screen.Items("Work"));
        Assert.Equal(["[ ] Study C# async | every day | 4 x 25/5"], screen.Items("Study"));

        // And the day after, without touching the window.
        Clock.Advance(TimeSpan.FromDays(1));
        screen.Settle();
        Assert.Equal("Thursday, December 24", screen.Date);
        Assert.Equal(["[ ] Inbox to zero | every day | 15 min", "[ ] Write release notes | carried 2 days | 2 x 50/10"], screen.Items("Work"));
    }

    [AvaloniaFact]
    public void The_new_day_does_not_bring_back_an_item_that_a_second_copy_of_Roma_checked_off()
    {
        SeedMockupDay();
        var screen = Start();
        CheckOffTheBankInASecondCopy();
        // This window has not read that and shows the item open.
        Assert.Contains("[ ] Call the bank", screen.Items("Personal"));

        Clock.Advance(TimeSpan.FromDays(1));
        screen.Settle();

        // It was done on Tuesday, so Wednesday does not carry it over, and its done day stays Tuesday.
        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day"], screen.Items("Personal"));
        AssertTheBankWasDoneOnTuesday();
    }

    [AvaloniaTheory]
    [InlineData("Add section", "Personal, Work, Study, Home")]
    [InlineData("Move Work up", "Work, Personal, Study")]
    [InlineData("Move Work down", "Personal, Study, Work")]
    [InlineData("Save the name", "Personal, Work, Reading")]
    public void Changing_a_section_after_the_day_changed_shows_the_new_day_from_the_saved_list(string buttonName, string sections)
    {
        SeedMockupDay();
        var screen = Start();
        CheckOffTheBankInASecondCopy();
        screen.Type("New section name", "Home");
        screen.Click("Rename Study");
        screen.Type("Reading");
        screen.Click("Delete Stretch");
        var button = screen.Button(buttonName);

        // The clock passes 4:00 AM and the button is used before the day timer gets its turn.
        Clock.Advance(TimeSpan.FromDays(1));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        screen.Settle();

        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Equal(sections, string.Join(", ", SavedSections()));
        // The bank item was done on Tuesday, and Tuesday's delete question about Stretch is closed.
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day"], screen.Items("Personal"));
        AssertTheBankWasDoneOnTuesday();
    }

    [AvaloniaFact]
    public void The_saved_list_is_read_later_when_an_unsaved_change_held_it_up_at_the_new_day()
    {
        SeedMockupDay();
        var screen = Start();
        CheckOffTheBankInASecondCopy();
        Sql("ALTER TABLE OneOffItem RENAME TO Hidden");
        screen.Type("New item in Work", "Reply to Sam");
        screen.Press(PhysicalKey.Enter);
        Clock.Advance(TimeSpan.FromDays(1));
        screen.Settle();
        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Contains("[ ] Call the bank | carried from yesterday", screen.Items("Personal"));

        Sql("ALTER TABLE Hidden RENAME TO OneOffItem");
        Clock.Advance(TimeSpan.FromMinutes(1));
        screen.Settle();

        Assert.Null(screen.SaveError);
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day"], screen.Items("Personal"));
        Assert.Contains("[ ] Reply to Sam | carried from yesterday", screen.Items("Work"));
        Assert.Contains("[ ] Reply to Sam", SavedItems("Work"));
        AssertTheBankWasDoneOnTuesday();
    }

    [AvaloniaFact]
    public void Checking_an_item_after_a_failed_read_at_the_new_day_reads_the_saved_list_first()
    {
        SeedMockupDay();
        var screen = Start();
        CheckOffTheBankInASecondCopy();
        Sql("ALTER TABLE CollapsedSection RENAME TO Hidden");
        Clock.Advance(TimeSpan.FromDays(1));
        screen.Settle();
        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Contains("[ ] Call the bank | carried from yesterday", screen.Items("Personal"));

        Sql("ALTER TABLE Hidden RENAME TO CollapsedSection");
        screen.Click<CheckBox>("Call the bank");

        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day"], screen.Items("Personal"));
        AssertTheBankWasDoneOnTuesday();
    }

    [AvaloniaFact]
    public void The_new_day_keeps_a_change_that_could_not_be_saved_yet()
    {
        Seed(list => list.AddSection("Work"));
        var screen = Start();
        Sql("ALTER TABLE OneOffItem RENAME TO Hidden");
        screen.Type("New item in Work", "Reply to Sam");
        screen.Press(PhysicalKey.Enter);

        // The saved list has no such item, so reading it again now would lose it.
        Clock.Advance(TimeSpan.FromDays(1));
        screen.Settle();

        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Equal(["[ ] Reply to Sam | carried from yesterday"], screen.Items("Work"));
        Assert.StartsWith("Roma could not save your last change.", screen.SaveError);

        Sql("ALTER TABLE Hidden RENAME TO OneOffItem");
        screen.Click<CheckBox>("Reply to Sam");

        Assert.Null(screen.SaveError);
        Assert.Equal(["[x] Reply to Sam"], SavedItems("Work"));
    }

    [AvaloniaFact]
    public void A_check_made_on_yesterdays_list_after_the_day_changed_is_not_applied()
    {
        SeedMockupDay();
        var screen = Start();
        var stretch = screen.CheckBox("Stretch");

        // The clock passes 4:00 AM and the box is used before the window has caught up.
        Clock.Advance(TimeSpan.FromDays(1));
        stretch.IsChecked = true;
        screen.Settle();

        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day", "[ ] Call the bank | carried from yesterday"], screen.Items("Personal"));
        Assert.DoesNotContain(SavedChecklist().GetDay(Dec22).Sections[0].Items, i => i.IsDone);
        Assert.DoesNotContain(Saved().Sections[0].Items, i => i.IsDone);
    }

    [AvaloniaFact]
    public void An_item_added_after_the_day_changed_belongs_to_the_new_day()
    {
        SeedMockupDay();
        var screen = Start();
        screen.Type("New item in Work", "Reply to Sam");

        Clock.Advance(TimeSpan.FromDays(1));
        screen.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        screen.Settle();

        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Contains("[ ] Reply to Sam", screen.Items("Work"));
        Assert.DoesNotContain(SavedChecklist().GetDay(Dec22).Sections[1].Items, i => i.Title == "Reply to Sam");
    }

    [AvaloniaFact]
    public void Everything_done_through_the_window_is_still_there_after_a_restart()
    {
        var screen = Start();
        screen.Type("New section name", "Home");
        screen.Press(PhysicalKey.Enter);
        screen.Type("Work");
        screen.Press(PhysicalKey.Enter);
        screen.Type("New item in Home", "Water the plants");
        screen.Click<CheckBox>("Repeat the new item in Home every day");
        screen.Click("Add item to Home");
        screen.Type("Buy milk");
        screen.Press(PhysicalKey.Enter);
        screen.Type("New item in Work", "Reply to Sam");
        screen.Press(PhysicalKey.Enter);
        screen.Click<CheckBox>("Water the plants");
        screen.Click("Delete Reply to Sam");
        screen.Click("Move Work up");
        screen.Click("Rename Work");
        screen.Type("Day job");
        screen.Press(PhysicalKey.Enter);
        screen.Click("Collapse Day job, 0 of 0 done");

        screen = Start();

        Assert.Equal("Tuesday, December 22", screen.Date);
        Assert.Equal("1 of 2 done", screen.Progress);
        Assert.Equal(["Day job 0/0", "Home 1/2"], screen.Sections);
        Assert.Equal(["[x] Water the plants | every day", "[ ] Buy milk"], screen.Items("Home"));
        Assert.False(screen.Has<TextBox>("New item in Day job"));
    }

    [AvaloniaFact]
    public void A_change_that_cannot_be_saved_is_reported_on_the_screen()
    {
        Seed(list => list.AddSection("Work"));
        var screen = Start();
        Assert.Null(screen.SaveError);

        Sql("DROP TABLE OneOffItem");
        screen.Type("New item in Work", "Reply to Sam");
        screen.Press(PhysicalKey.Enter);

        Assert.StartsWith("Roma could not save your last change.", screen.SaveError);
    }

    [AvaloniaFact]
    public void Collapsing_a_section_keeps_the_save_error_until_the_unsaved_change_is_saved()
    {
        Seed(list => list.AddSection("Work"));
        var screen = Start();
        Sql("ALTER TABLE OneOffItem RENAME TO Hidden");
        screen.Type("New item in Work", "Reply to Sam");
        screen.Press(PhysicalKey.Enter);

        screen.Click("Collapse Work, 0 of 1 done");

        Assert.Empty(screen.Items("Work"));
        Assert.StartsWith("Roma could not save your last change.", screen.SaveError);

        Sql("ALTER TABLE Hidden RENAME TO OneOffItem");
        screen.Click("Expand Work, 0 of 1 done");

        Assert.Null(screen.SaveError);
        Assert.Equal(["[ ] Reply to Sam"], SavedItems("Work"));
    }

    [AvaloniaFact]
    public void A_collapse_that_cannot_be_saved_is_undone_and_does_not_promise_another_try()
    {
        SeedMockupDay();
        var screen = Start();
        Sql("DROP TABLE CollapsedSection");

        screen.Click("Collapse Work, 0 of 2 done");

        Assert.Equal(2, screen.Items("Work").Count);
        Assert.StartsWith("Roma could not collapse or expand the section, so it stays as it was.", screen.SaveError);
        Assert.DoesNotContain("try again", screen.SaveError);
    }
}
