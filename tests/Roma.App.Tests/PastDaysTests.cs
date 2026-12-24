using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Roma.App.History;
using Roma.Core.Days;
using Xunit;

namespace Roma.App.Tests;

/// <summary>The streak and weekly time on today's routine items, and the past days view, used through the window.</summary>
public sealed class PastDaysTests : PastDaysTest
{
    // Today's list

    [AvaloniaFact]
    public void Routine_items_in_todays_list_show_the_days_done_and_this_weeks_focus_time()
    {
        SeedNineDays();

        var screen = Start();

        Assert.Equal("Tuesday, December 22", screen.Date);
        // Done on five of the seven days from December 16 to 22, and 30, 60 and 60 minutes since Sunday.
        Assert.Equal("5 of 7 days, 2h 30m", screen.Streak("Practice guitar"));
        // An item with no focus time this week shows the days alone.
        Assert.Equal("1 of 7 days", screen.Streak("Stretch"));
        Assert.Equal("3 of 7 days", screen.Streak("Inbox to zero"));
        // The tags are as before.
        Assert.Equal(["[ ] Practice guitar | every day | 30 min", "[ ] Stretch | every day"], screen.Items("Personal"));
    }

    [AvaloniaFact]
    public void One_off_items_show_no_streak()
    {
        SeedNineDays();

        var screen = Start();

        Assert.Equal(["[ ] Inbox to zero | every day", "[ ] Write release notes | carried from yesterday"], screen.Items("Work"));
        Assert.Null(screen.Streak("Write release notes"));
    }

    [AvaloniaFact]
    public void Checking_a_routine_item_counts_today_at_once()
    {
        SeedNineDays();
        var screen = Start();

        screen.Click<CheckBox>("Practice guitar");
        Assert.Equal("6 of 7 days, 2h 30m", screen.Streak("Practice guitar"));

        screen.Click<CheckBox>("Practice guitar");
        Assert.Equal("5 of 7 days, 2h 30m", screen.Streak("Practice guitar"));
    }

    [AvaloniaFact]
    public void A_new_routine_item_starts_at_0_of_7_days()
    {
        SeedNineDays();
        var screen = Start();

        screen.Click<CheckBox>("Repeat the new item in Work every day");
        screen.Type("New item in Work", "Plan tomorrow");
        screen.Press(PhysicalKey.Enter);

        Assert.Equal("0 of 7 days", screen.Streak("Plan tomorrow"));
    }

    [AvaloniaFact]
    public void This_week_starts_on_the_first_day_of_the_week_of_the_computers_locale()
    {
        SeedNineDays();

        // The week starts on Sunday in the United States and on Monday in the United Kingdom,
        // so there Sunday's 30 minutes belong to last week.
        Assert.Equal("5 of 7 days, 2h 30m", Start(culture: "en-US").Streak("Practice guitar"));
        Assert.Equal("5 of 7 days, 2h", Start(culture: "en-GB").Streak("Practice guitar"));
    }

    [AvaloniaFact]
    public void The_streak_moves_on_when_the_new_day_starts_at_4_AM()
    {
        SeedNineDays();
        var screen = Start();

        // 4:00 AM on Wednesday: December 16, a day done, is no longer among the last seven days.
        GoTo(Dec(23), 4);
        screen.Settle();

        Assert.Equal("Wednesday, December 23", screen.Date);
        Assert.Equal("4 of 7 days, 2h 30m", screen.Streak("Practice guitar"));
    }

    // The days to pick from

    [AvaloniaFact]
    public void Past_days_opens_the_days_before_today_newest_first_with_what_was_done()
    {
        SeedNineDays();
        var screen = Start();

        screen.Click("Past days");

        Assert.Equal(["December 2026"], screen.Sections);
        Assert.Equal(
            [
                "Monday, December 21 | 2 of 4 done \u00b7 1h 50m logged",
                "Sunday, December 20 | 1 of 3 done \u00b7 30m logged",
                "Saturday, December 19 | 0 of 3 done",
                "Friday, December 18 | 2 of 3 done",
                "Thursday, December 17 | 2 of 3 done",
                "Wednesday, December 16 | 3 of 4 done",
                "Tuesday, December 15 | 1 of 4 done",
                "Monday, December 14 | 1 of 4 done",
            ],
            screen.PastDays);
        // Today's list is out of the way.
        Assert.False(screen.Has<Button>("Add section"));
        Assert.False(screen.Has<Button>("Show older days"));
    }

    [AvaloniaFact]
    public void A_new_database_has_no_past_days_and_says_so()
    {
        var screen = Start();

        screen.Click("Past days");

        Assert.Empty(screen.PastDays);
        Assert.Contains("No past days yet. A day shows here once it is over.", screen.Texts);
        Assert.Equal("Back to today", screen.FocusedName);

        screen.Click("Back to today");
        Assert.Equal("Tuesday, December 22", screen.Date);
        Assert.Equal("Past days", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Back_to_today_shows_todays_list_again_and_it_still_works()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Past days");

        screen.Click("Back to today");
        screen.Type("New item in Work", "Reply to Sam");
        screen.Press(PhysicalKey.Enter);

        Assert.Equal("Tuesday, December 22", screen.Date);
        Assert.Equal(["[ ] Inbox to zero | every day", "[ ] Write release notes | carried from yesterday", "[ ] Reply to Sam"], screen.Items("Work"));
        Assert.Contains("[ ] Reply to Sam", SavedItems("Work"));
    }

    [AvaloniaFact]
    public void Days_in_another_year_are_shown_with_the_year_and_grouped_by_month()
    {
        GoTo(new DateOnly(2025, 12, 30));
        Seed(list => list.AddRoutineItem(new DateOnly(2025, 12, 30), list.AddSection("Home").Id, "Stretch"));
        GoTo(new DateOnly(2026, 1, 3));

        var screen = Start();
        screen.Click("Past days");

        Assert.Equal(["January 2026", "December 2025"], screen.Sections);
        Assert.Equal(
            [
                "Friday, January 2 | 0 of 1 done",
                "Thursday, January 1 | 0 of 1 done",
                "Wednesday, December 31, 2025 | 0 of 1 done",
                "Tuesday, December 30, 2025 | 0 of 1 done",
            ],
            screen.PastDays);
    }

    // A past day

    [AvaloniaFact]
    public void Picking_a_day_shows_its_list_with_each_items_check_state_and_logged_time()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Past days");

        screen.OpenPastDay("Monday, December 21");

        Assert.Equal("Monday, December 21", screen.PastDate);
        Assert.Equal("2 of 4 done \u00b7 1h 50m logged", screen.PastProgress);
        Assert.Equal(["Personal 2/2", "Work 0/2"], screen.Sections);
        Assert.Equal(["[x] Practice guitar | every day | 1h", "[x] Stretch | every day"], screen.Items("Personal"));
        Assert.Equal(["[ ] Inbox to zero | every day", "[ ] Write release notes | 50m"], screen.Items("Work"));
    }

    [AvaloniaFact]
    public void A_past_day_is_read_only()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Past days");
        screen.OpenPastDay("Monday, December 21");

        // Nothing to add, delete, rename or move, and the checks do not take a click.
        Assert.Empty(screen.Shown<TextBox>());
        Assert.Equal(["Back to past days", "Previous day", "Next day"], screen.Shown<Button>().Where(b => b is not CheckBox).Select(Screen.SpokenName));
        Assert.All(screen.Shown<CheckBox>(), check => Assert.False(check.IsEnabled));
        screen.Click<CheckBox>("Inbox to zero");
        screen.Click<CheckBox>("Practice guitar");

        Assert.Equal(["[x] Practice guitar | every day | 1h", "[x] Stretch | every day"], screen.Items("Personal"));
        Assert.Equal(["[ ] Inbox to zero | every day", "[ ] Write release notes | 50m"], screen.Items("Work"));
        var saved = SavedChecklist().GetDay(Dec(21));
        Assert.Equal((2, 4), (saved.DoneCount, saved.TotalCount));
    }

    [AvaloniaFact]
    public void A_carried_one_off_item_shows_on_each_day_it_was_carried_and_is_done_on_the_day_it_was_checked()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Past days");

        screen.OpenPastDay("Monday, December 14");
        Assert.Contains("[ ] Call the bank", screen.Items("Personal"));
        screen.Click("Next day");
        Assert.Contains("[ ] Call the bank | carried 1 day", screen.Items("Personal"));
        screen.Click("Next day");
        Assert.Contains("[x] Call the bank | carried 2 days", screen.Items("Personal"));
        screen.Click("Next day");
        Assert.DoesNotContain(screen.Items("Personal"), item => item.Contains("Call the bank", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void A_day_Roma_was_not_opened_shows_its_routine_items_not_done()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Past days");

        screen.OpenPastDay("Saturday, December 19");

        Assert.Equal("0 of 3 done", screen.PastProgress);
        Assert.Equal(["[ ] Practice guitar | every day", "[ ] Stretch | every day"], screen.Items("Personal"));
        Assert.Equal(["[ ] Inbox to zero | every day"], screen.Items("Work"));
    }

    [AvaloniaFact]
    public void Previous_day_and_Next_day_step_through_the_days_and_stop_at_the_ends()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Past days");
        screen.OpenPastDay("Tuesday, December 15");
        Assert.True(screen.Button("Previous day").IsEnabled);

        screen.Click("Previous day");
        Assert.Equal("Monday, December 14", screen.PastDate);
        Assert.False(screen.Button("Previous day").IsEnabled);
        // The button that was used cannot be used again, so the focus goes to the one that can.
        Assert.Equal("Next day", screen.FocusedName);

        for (var i = 0; i < 7; i++)
        {
            screen.Click("Next day");
        }

        // Yesterday is the last past day.
        Assert.Equal("Monday, December 21", screen.PastDate);
        Assert.False(screen.Button("Next day").IsEnabled);
        Assert.Equal("Previous day", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Back_to_past_days_returns_to_the_days_with_the_focus_on_the_day_that_was_open()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Past days");
        screen.OpenPastDay("Friday, December 18");
        screen.Click("Previous day");

        screen.Click("Back to past days");

        Assert.Equal(8, screen.PastDays.Count);
        Assert.Equal("Thursday, December 17, 2 of 3 done", screen.FocusedName);
    }

    [AvaloniaFact]
    public void Items_stopped_or_removed_from_one_day_or_added_since_show_only_on_their_own_days()
    {
        GoTo(Dec(18));
        Seed(list =>
        {
            var home = list.AddSection("Home").Id;
            list.AddRoutineItem(Dec(18), home, "Stretch");
            list.AddRoutineItem(Dec(18), home, "Journal");
        });
        GoTo(Dec(19));
        Seed(list => list.RemoveRoutineItemFromDay(Dec(19), list.RoutineItems.Single(i => i.Title == "Stretch").Id));
        GoTo(Dec(20));
        Seed(list => list.StopRepeating(Dec(20), list.RoutineItems.Single(i => i.Title == "Journal").Id));
        GoTo(Dec(22));
        Seed(list => list.AddRoutineItem(Dec(22), list.Sections.Single().Id, "Read"));

        var screen = Start();
        Assert.Equal(["[ ] Stretch | every day", "[ ] Read | every day"], screen.Items("Home"));
        screen.Click("Past days");
        screen.OpenPastDay("Friday, December 18");
        Assert.Equal(["[ ] Stretch | every day", "[ ] Journal | every day"], screen.Items("Home"));
        screen.Click("Next day");
        Assert.Equal(["[ ] Journal | every day"], screen.Items("Home"));
        screen.Click("Next day");
        Assert.Equal(["[ ] Stretch | every day"], screen.Items("Home"));
        screen.Click("Next day");
        Assert.Equal(["[ ] Stretch | every day"], screen.Items("Home"));
    }

    [AvaloniaFact]
    public void A_renamed_section_shows_under_its_new_name_on_past_days()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Rename Work");
        screen.Type("Day job");
        screen.Press(PhysicalKey.Enter);

        screen.Click("Past days");
        screen.OpenPastDay("Monday, December 21");

        Assert.Equal(["Personal 2/2", "Day job 0/2"], screen.Sections);
    }

    [AvaloniaFact]
    public void A_section_with_nothing_on_a_day_is_left_out_and_a_day_with_nothing_says_so()
    {
        SeedLongNamesThenNothing();
        Seed(list => list.AddSection("Empty"));
        var screen = Start();
        screen.Click("Past days");
        Assert.Equal(
            ["Monday, December 21 | Nothing on the list", "Sunday, December 20 | Nothing on the list", "Saturday, December 19 | 1 of 2 done \u00b7 2h 15m logged"],
            screen.PastDays);

        screen.OpenPastDay("Saturday, December 19");
        Assert.Equal(["A section with a long name that has to wrap at the smallest size 1/2"], screen.Sections);

        screen.Click("Next day");
        Assert.Empty(screen.Sections);
        Assert.Contains("Nothing was on the list on this day.", screen.Texts);
    }

    // New days and long histories

    [AvaloniaFact]
    public void When_a_new_day_starts_while_the_past_days_are_open_yesterday_joins_them()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click<CheckBox>("Stretch");
        screen.Click("Past days");
        Assert.Equal(8, screen.PastDays.Count);

        GoTo(Dec(23), 4);
        screen.Settle();

        Assert.Equal(9, screen.PastDays.Count);
        Assert.Equal("Tuesday, December 22 | 1 of 4 done \u00b7 1h logged", screen.PastDays[0]);
        screen.Click("Back to today");
        Assert.Equal("Wednesday, December 23", screen.Date);
    }

    [AvaloniaFact]
    public void A_past_day_stays_open_when_a_new_day_starts_and_then_has_a_next_day()
    {
        SeedNineDays();
        var screen = Start();
        screen.Click("Past days");
        screen.OpenPastDay("Monday, December 21");
        Assert.False(screen.Button("Next day").IsEnabled);

        GoTo(Dec(23), 4);
        screen.Settle();

        Assert.Equal("Monday, December 21", screen.PastDate);
        screen.Click("Next day");
        Assert.Equal("Tuesday, December 22", screen.PastDate);
    }

    [AvaloniaFact]
    public void A_year_of_days_opens_three_months_at_a_time()
    {
        SeedAYear();
        var screen = Start();

        screen.Click("Past days");

        // December 1 to 21, November and October: no row is made for the months before.
        Assert.Equal(["December 2026", "November 2026", "October 2026"], screen.Sections);
        Assert.Equal(21 + 30 + 31, screen.PastDays.Count);
        Assert.Equal("Monday, December 21 | 4 of 5 done \u00b7 50m logged", screen.PastDays[0]);

        screen.Click("Show older days");
        Assert.Equal(6, screen.Sections.Count);
        // The focus is on the newest of the days that were added.
        Assert.StartsWith("Wednesday, September 30,", screen.FocusedName, StringComparison.Ordinal);

        screen.Click("Show older days");
        screen.Click("Show older days");
        screen.Click("Show older days");
        Assert.Equal(13, screen.Sections.Count);
        Assert.Equal(365, screen.PastDays.Count);
        Assert.Equal("Monday, December 22, 2025 | 3 of 4 done \u00b7 50m logged", screen.PastDays[^1]);
        Assert.False(screen.Has<Button>("Show older days"));
        Assert.Equal(3, HistoryViewModel.MonthsPerPage);
    }

    [AvaloniaFact]
    public void Stepping_back_past_the_months_shown_brings_their_days_in_when_going_back_to_the_days()
    {
        SeedAYear();
        var screen = Start();
        screen.Click("Past days");
        screen.OpenPastDay("Thursday, October 1");

        screen.Click("Previous day");
        Assert.Equal("Wednesday, September 30", screen.PastDate);
        screen.Click("Back to past days");

        Assert.Equal(["December 2026", "November 2026", "October 2026", "September 2026"], screen.Sections);
        Assert.StartsWith("Wednesday, September 30,", screen.FocusedName, StringComparison.Ordinal);
    }

    /// <summary>
    /// A year of days up to today: three routine items done every day, a one-off item a day that is done the day after,
    /// and 50 minutes logged a day.
    /// </summary>
    private void SeedAYear()
    {
        var first = Dec(22).AddDays(-365);
        GoTo(first);
        var entries = new List<(Guid Item, DateOnly Day)>();
        Seed(list =>
        {
            var home = list.AddSection("Home").Id;
            var routine = new[] { "Practice guitar", "Stretch", "Journal" }.Select(title => list.AddRoutineItem(first, home, title)).ToList();
            for (var day = first; day < Dec(22); day = day.AddDays(1))
            {
                GoTo(day);
                foreach (var item in routine)
                {
                    list.SetDone(day, ItemKind.Routine, item.Id, true);
                }

                list.AddOneOffItem(day, home, $"Errand of {day:MMM d}");
                foreach (var carried in list.GetToday().Sections.SelectMany(s => s.Items).Where(i => i.CarriedDays > 0).ToList())
                {
                    list.SetDone(day, ItemKind.OneOff, carried.Id, true);
                }

                entries.Add((routine[0].Id, day));
            }
        });
        var database = Roma.Storage.RomaDatabase.Open(DbPath, Clock);
        using (var context = database.CreateContext())
        {
            foreach (var (item, day) in entries)
            {
                var started = new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(-6)).UtcDateTime;
                context.TimeEntries.Add(new Roma.Core.Timers.TimeEntry
                {
                    Id = Guid.NewGuid(),
                    ItemId = item,
                    ItemKind = ItemKind.Routine,
                    Day = day,
                    StartedAtUtc = started,
                    EndedAtUtc = started.AddMinutes(50),
                    Seconds = 50 * 60,
                    DeviceId = database.DeviceId,
                    Finished = true,
                });
            }

            context.SaveChanges();
        }

        GoTo(Dec(22));
    }
}
