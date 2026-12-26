using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Core.Tests;

/// <summary>Deleting a section, moving the items it keeps, and the items whose section is gone.</summary>
public class SectionDeleteTests
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);
    private static readonly DateOnly Dec23 = new(2026, 12, 23);

    private readonly TestClock _clock = TestClock.At(2026, 12, 22);
    private readonly Checklist _list;
    private readonly Section _work;
    private readonly Section _home;

    public SectionDeleteTests()
    {
        _list = new Checklist(_clock);
        _work = _list.AddSection("Work");
        _home = _list.AddSection("Home");
    }

    private void NextDay() => _clock.Advance(TimeSpan.FromDays(1));

    private static IReadOnlyList<string> Titles(DayList day, string section) =>
        [.. day.Sections.Single(s => s.Name == section).Items.Select(i => i.Title)];

    private static IReadOnlyList<string> Names(DayList day) => [.. day.Sections.Select(s => s.Name)];

    [Fact]
    public void An_empty_section_is_deleted_without_another_one()
    {
        _list.DeleteSection(_work.Id);

        Assert.Equal(["Home"], Names(_list.GetToday()));
        Assert.Equal([_home], _list.Sections);
    }

    [Fact]
    public void A_section_that_keeps_items_is_not_deleted_without_a_section_for_them()
    {
        var report = _list.AddOneOffItem(Dec22, _work.Id, "Write report");

        Assert.Throws<InvalidOperationException>(() => _list.DeleteSection(_work.Id));

        Assert.Equal(["Work", "Home"], Names(_list.GetToday()));
        Assert.Equal(_work.Id, Assert.Single(_list.OneOffItems).SectionId);
        Assert.Equal(report, Assert.Single(_list.OneOffItems));
    }

    [Fact]
    public void Items_that_today_does_not_show_are_kept_too()
    {
        var done = _list.AddOneOffItem(Dec22, _work.Id, "Done yesterday");
        _list.SetDone(Dec22, ItemKind.OneOff, done.Id, true);
        var removed = _list.AddRoutineItem(Dec22, _work.Id, "Not today");
        var stopped = _list.AddRoutineItem(Dec22, _work.Id, "Stopped");
        NextDay();
        _list.RemoveRoutineItemFromDay(Dec23, removed.Id);
        _list.StopRepeating(Dec23, stopped.Id);
        Assert.Empty(Titles(_list.GetToday(), "Work"));

        Assert.Equal(3, _list.CountItems(_work.Id));
        Assert.Equal(0, _list.CountItems(_home.Id));
        Assert.Throws<InvalidOperationException>(() => _list.DeleteSection(_work.Id));

        _list.DeleteSection(_work.Id, _home.Id);

        Assert.Equal(3, _list.CountItems(_home.Id));
        Assert.Equal(["Done yesterday", "Not today", "Stopped"], Titles(_list.GetDay(Dec22), "Home"));
        // The item that was removed from today only is back tomorrow, in the other section.
        NextDay();
        Assert.Equal(["Not today"], Titles(_list.GetToday(), "Home"));
    }

    [Fact]
    public void The_items_go_after_those_already_there_in_the_order_they_had()
    {
        _list.AddOneOffItem(Dec22, _home.Id, "Water the plants");
        _list.AddRoutineItem(Dec22, _home.Id, "Stretch");
        _list.AddRoutineItem(Dec22, _work.Id, "Inbox to zero");
        _list.AddOneOffItem(Dec22, _work.Id, "Write report");
        _list.AddRoutineItem(Dec22, _work.Id, "Plan tomorrow");
        _list.AddOneOffItem(Dec22, _work.Id, "Call the bank");

        _list.DeleteSection(_work.Id, _home.Id);

        Assert.Equal(
            ["Water the plants", "Stretch", "Inbox to zero", "Write report", "Plan tomorrow", "Call the bank"],
            Titles(_list.GetToday(), "Home"));
        // A new item still goes last.
        _list.AddOneOffItem(Dec22, _home.Id, "Buy milk");
        Assert.Equal("Buy milk", Titles(_list.GetToday(), "Home")[^1]);
    }

    [Fact]
    public void Items_that_shared_a_place_keep_the_order_they_were_shown_in()
    {
        // Two computers each added an item offline, so both have the same sort order.
        var section = new Section { Id = Guid.NewGuid(), Name = "Errands", SortOrder = 2 };
        var first = new OneOffItem { Id = new Guid("00000000-0000-0000-0000-000000000001"), SectionId = section.Id, Title = "First", SortOrder = 0, Day = Dec22 };
        var second = new OneOffItem { Id = new Guid("00000000-0000-0000-0000-000000000002"), SectionId = section.Id, Title = "Second", SortOrder = 0, Day = Dec22 };
        var routine = new RoutineItem { Id = new Guid("00000000-0000-0000-0000-000000000003"), SectionId = section.Id, Title = "Routine", SortOrder = 0, StartsOn = Dec22 };
        var list = new Checklist(_clock, [_home, section], [routine], [], [second, first]);
        var before = Titles(list.GetToday(), "Errands");

        list.DeleteSection(section.Id, _home.Id);

        Assert.Equal(["Routine", "First", "Second"], before);
        Assert.Equal(before, Titles(list.GetToday(), "Home"));
        Assert.Equal(3, list.RoutineItems.Select(i => i.SortOrder).Concat(list.OneOffItems.Select(i => i.SortOrder)).Distinct().Count());
    }

    [Fact]
    public void A_moved_item_keeps_everything_but_its_section_and_its_place()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Practice guitar", TimerSetup.Countdown(30));
        var report = _list.AddOneOffItem(Dec22, _work.Id, "Write report", TimerSetup.FocusRounds(50, 10, 2));
        _list.SetDone(Dec22, ItemKind.Routine, guitar.Id, true);
        _list.AddTimeEntry(Entry(ItemKind.Routine, guitar.Id, Dec22, minutes: 30));
        _list.AddTimeEntry(Entry(ItemKind.OneOff, report.Id, Dec22, minutes: 50));
        NextDay();
        var guitarBefore = _list.GetToday().Sections[0].Items.Single(i => i.Id == guitar.Id);
        var reportBefore = _list.GetToday().Sections[0].Items.Single(i => i.Id == report.Id);
        var checks = _list.RoutineChecks.ToList();

        _list.DeleteSection(_work.Id, _home.Id);

        var home = _list.GetToday().Sections.Single();
        Assert.Equal(guitarBefore with { SortOrder = 0 }, home.Items[0]);
        Assert.Equal(reportBefore with { SortOrder = 1 }, home.Items[1]);
        Assert.Equal(new RoutineStreak(1, 30 * 60), home.Items[0].Streak);
        Assert.Equal(1, home.Items[1].CarriedDays);
        Assert.Equal(checks, _list.RoutineChecks);
        Assert.Equal(guitar with { SectionId = _home.Id }, Assert.Single(_list.RoutineItems));
        Assert.Equal(report with { SectionId = _home.Id, SortOrder = 1 }, Assert.Single(_list.OneOffItems));
        // The day before shows them where they are now, with what was done and logged then.
        var yesterday = _list.GetDay(Dec22).Sections.Single();
        Assert.Equal([(true, 30 * 60), (false, 50 * 60)], yesterday.Items.Select(i => (i.IsDone, i.LoggedSeconds)));
        Assert.Equal(new DaySummary(Dec22, 1, 2, 80 * 60), Assert.Single(_list.GetPastDays()));
    }

    [Fact]
    public void The_items_only_go_to_another_section_that_is_there()
    {
        _list.AddOneOffItem(Dec22, _work.Id, "Write report");

        Assert.ThrowsAny<ArgumentException>(() => _list.DeleteSection(_work.Id, _work.Id));
        Assert.Throws<KeyNotFoundException>(() => _list.DeleteSection(_work.Id, Guid.NewGuid()));
        Assert.Throws<KeyNotFoundException>(() => _list.DeleteSection(_work.Id, Checklist.NoSection));
        Assert.Throws<KeyNotFoundException>(() => _list.DeleteSection(Guid.NewGuid(), _home.Id));

        Assert.Equal(["Work", "Home"], Names(_list.GetToday()));
        Assert.Equal(["Write report"], Titles(_list.GetToday(), "Work"));
    }

    [Fact]
    public void The_only_section_is_replaced_by_a_new_one_that_takes_its_items()
    {
        _list.DeleteSection(_home.Id);
        _list.AddOneOffItem(Dec22, _work.Id, "Write report");
        _list.AddRoutineItem(Dec22, _work.Id, "Stretch");

        Assert.ThrowsAny<ArgumentException>(() => _list.ReplaceSection(_work.Id, "  "));
        Assert.Equal([_work], _list.Sections);

        var office = _list.ReplaceSection(_work.Id, " Office ");

        Assert.Equal("Office", office.Name);
        Assert.NotEqual(_work.Id, office.Id);
        Assert.Equal([office], _list.Sections);
        Assert.Equal(["Write report", "Stretch"], Titles(_list.GetToday(), "Office"));
    }

    [Fact]
    public void A_replacing_section_takes_the_place_of_the_old_one()
    {
        _list.AddSection("Study");
        _list.AddOneOffItem(Dec22, _home.Id, "Water the plants");

        _list.ReplaceSection(_home.Id, "House");

        Assert.Equal(["Work", "House", "Study"], Names(_list.GetToday()));
        Assert.True(_list.MoveSectionDown(_list.Sections.Single(s => s.Name == "House").Id));
        Assert.Equal(["Work", "Study", "House"], Names(_list.GetToday()));
    }

    [Fact]
    public void An_item_whose_section_is_gone_shows_first_under_No_section()
    {
        var gone = Guid.NewGuid();
        var milk = new OneOffItem { Id = Guid.NewGuid(), SectionId = gone, Title = "Buy milk", SortOrder = 4, Day = Dec22 };
        var walk = new RoutineItem { Id = Guid.NewGuid(), SectionId = Guid.NewGuid(), Title = "Walk", SortOrder = 1, StartsOn = Dec22 };
        var list = new Checklist(_clock, [_work], [walk], [], [milk], deletedSections: [milk.SectionId, walk.SectionId]);
        list.AddOneOffItem(Dec22, _work.Id, "Write report");

        var today = list.GetToday();

        Assert.Equal(["No section", "Work"], Names(today));
        Assert.Equal(Checklist.NoSection, today.Sections[0].Id);
        Assert.Equal(["Walk", "Buy milk"], Titles(today, "No section"));
        Assert.Equal(3, today.TotalCount);
        Assert.Equal(2, list.CountItems(Checklist.NoSection));
        // They are items like the others.
        list.SetDone(Dec22, ItemKind.OneOff, milk.Id, true);
        list.SetDone(Dec22, ItemKind.Routine, walk.Id, true);
        Assert.Equal(2, list.GetToday().Sections[0].DoneCount);
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(new DaySummary(Dec22, 2, 3, 0), Assert.Single(list.GetPastDays()));
        // Nothing can be added there, and it is no section to rename or move.
        Assert.Throws<KeyNotFoundException>(() => list.AddOneOffItem(Dec23, Checklist.NoSection, "More"));
        Assert.Throws<KeyNotFoundException>(() => list.RenameSection(Checklist.NoSection, "Lost"));
        Assert.Throws<KeyNotFoundException>(() => list.MoveSectionDown(Checklist.NoSection));
    }

    [Fact]
    public void A_list_without_such_items_has_no_such_place()
    {
        _list.AddOneOffItem(Dec22, _work.Id, "Write report");

        Assert.Equal(["Work", "Home"], Names(_list.GetToday()));
        Assert.Equal(0, _list.CountItems(Checklist.NoSection));
    }

    [Fact]
    public void The_items_without_a_section_are_moved_into_one_like_those_of_a_deleted_section()
    {
        var milk = new OneOffItem { Id = Guid.NewGuid(), SectionId = Guid.NewGuid(), Title = "Buy milk", SortOrder = 7, Day = Dec22 };
        var walk = new RoutineItem { Id = Guid.NewGuid(), SectionId = Guid.NewGuid(), Title = "Walk", SortOrder = 3, StartsOn = Dec22 };
        var list = new Checklist(_clock, [_work, _home], [walk], [], [milk], deletedSections: [milk.SectionId, walk.SectionId]);
        list.AddOneOffItem(Dec22, _home.Id, "Water the plants");

        Assert.Throws<InvalidOperationException>(() => list.DeleteSection(Checklist.NoSection));
        list.DeleteSection(Checklist.NoSection, _home.Id);

        Assert.Equal(["Work", "Home"], Names(list.GetToday()));
        Assert.Equal(["Water the plants", "Walk", "Buy milk"], Titles(list.GetToday(), "Home"));
        Assert.Equal([_work, _home], list.Sections);
    }

    [Fact]
    public void With_no_section_left_the_items_without_one_go_into_a_new_one()
    {
        var milk = new OneOffItem { Id = Guid.NewGuid(), SectionId = Guid.NewGuid(), Title = "Buy milk", SortOrder = 0, Day = Dec22 };
        var list = new Checklist(_clock, [], [], [], [milk], deletedSections: [milk.SectionId]);
        Assert.Equal(["No section"], Names(list.GetToday()));

        var errands = list.ReplaceSection(Checklist.NoSection, "Errands");

        Assert.Equal(["Errands"], Names(list.GetToday()));
        Assert.Equal(["Buy milk"], Titles(list.GetToday(), "Errands"));
        Assert.Equal(errands.Id, Assert.Single(list.OneOffItems).SectionId);
    }

    [Fact]
    public void An_item_whose_section_has_not_arrived_shows_apart_and_stays_when_the_others_move()
    {
        var milk = new OneOffItem { Id = Guid.NewGuid(), SectionId = Guid.NewGuid(), Title = "Buy milk", SortOrder = 7, Day = Dec22 };
        var walk = new RoutineItem { Id = Guid.NewGuid(), SectionId = Guid.NewGuid(), Title = "Walk", SortOrder = 3, StartsOn = Dec22 };
        var list = new Checklist(_clock, [_work], [walk], [], [milk], deletedSections: [milk.SectionId]);

        Assert.Equal(["No section", "Section not arrived yet", "Work"], Names(list.GetToday()));
        Assert.Equal(["Buy milk"], Titles(list.GetToday(), "No section"));
        Assert.Equal(["Walk"], Titles(list.GetToday(), "Section not arrived yet"));
        Assert.Equal(2, list.GetToday().TotalCount);
        Assert.Throws<KeyNotFoundException>(() => list.DeleteSection(Checklist.SectionNotArrived, _work.Id));
        Assert.Throws<KeyNotFoundException>(() => list.ReplaceSection(Checklist.SectionNotArrived, "Errands"));

        list.DeleteSection(Checklist.NoSection, _work.Id);

        Assert.Equal(["Section not arrived yet", "Work"], Names(list.GetToday()));
        Assert.Equal(["Buy milk"], Titles(list.GetToday(), "Work"));
        Assert.Equal(walk, Assert.Single(list.RoutineItems));
    }

    private TimeEntry Entry(ItemKind kind, Guid itemId, DateOnly day, int minutes)
    {
        var started = _clock.GetUtcNow().UtcDateTime;
        return new TimeEntry
        {
            Id = Guid.NewGuid(),
            ItemId = itemId,
            ItemKind = kind,
            Day = day,
            StartedAtUtc = started,
            EndedAtUtc = started.AddMinutes(minutes),
            Seconds = minutes * 60,
            DeviceId = Guid.NewGuid(),
            Finished = true,
        };
    }
}
