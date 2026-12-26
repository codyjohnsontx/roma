using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
using Roma.Core.Timers;
using Roma.Data;
using Xunit;

namespace Roma.Storage.Tests;

public class ChecklistStoreTests : TempDatabase
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);

    [Fact]
    public void A_new_database_loads_an_empty_checklist()
    {
        var store = ChecklistStore.Load(Open());

        Assert.Empty(store.Checklist.GetToday().Sections);
        Assert.Equal(Dec22, store.Checklist.Today);
    }

    [Fact]
    public void Saved_changes_are_loaded_after_a_restart()
    {
        var store = ChecklistStore.Load(Open());
        var list = store.Checklist;
        var work = list.AddSection("Work");
        var home = list.AddSection("Home");
        var guitar = list.AddRoutineItem(Dec22, home.Id, "Guitar", TimerSetup.Countdown(30));
        var call = list.AddOneOffItem(Dec22, work.Id, "Call the bank");
        list.AddOneOffItem(Dec22, work.Id, "Mistake");
        store.Save();

        list.SetDone(Dec22, ItemKind.Routine, guitar.Id, true);
        list.SetDone(Dec22, ItemKind.OneOff, call.Id, true);
        list.DeleteOneOffItem(Dec22, list.OneOffItems[1].Id);
        list.RenameSection(work.Id, "Day job");
        list.MoveSectionUp(home.Id);
        store.Save();

        var loaded = ChecklistStore.Load(Open()).Checklist;
        Assert.Equal(list.GetToday().Sections.Select(Describe), loaded.GetToday().Sections.Select(Describe));
        Assert.Equal(["Home: [x] Guitar 30 min", "Day job: [x] Call the bank"], loaded.GetToday().Sections.Select(Describe));
    }

    [Fact]
    public void Saving_writes_only_the_rows_that_changed()
    {
        var database = Open();
        var store = ChecklistStore.Load(database);
        var work = store.Checklist.AddSection("Work");
        var home = store.Checklist.AddSection("Home");
        store.Save();
        var firstSave = UtcNow;

        Clock.Advance(TimeSpan.FromMinutes(5));
        store.Checklist.RenameSection(home.Id, "House");
        store.Save();

        Assert.Equal(firstSave, NameChangedAt(database, work.Id));
        Assert.Equal(UtcNow, NameChangedAt(database, home.Id));
    }

    [Fact]
    public void A_deleted_item_is_marked_deleted_not_removed()
    {
        var store = ChecklistStore.Load(Open());
        var item = store.Checklist.AddOneOffItem(Dec22, store.Checklist.AddSection("Work").Id, "Mistake");
        store.Save();

        store.Checklist.DeleteOneOffItem(Dec22, item.Id);
        store.Save();

        Assert.Equal(1L, Sql("SELECT COUNT(*) FROM OneOffItem WHERE IsDeleted = 1"));
        Assert.Empty(ChecklistStore.Load(Open()).Checklist.OneOffItems);
    }

    [Fact]
    public void A_deleted_section_and_its_moved_items_are_written_and_queued_in_one_save()
    {
        var store = ChecklistStore.Load(Open());
        var work = store.Checklist.AddSection("Work");
        var home = store.Checklist.AddSection("Home");
        var call = store.Checklist.AddOneOffItem(Dec22, work.Id, "Call the bank");
        var guitar = store.Checklist.AddRoutineItem(Dec22, work.Id, "Guitar", TimerSetup.Countdown(30));
        store.Checklist.AddOneOffItem(Dec22, home.Id, "Water the plants");
        store.Save();
        store.Sync.Claim("ana", null);
        store.Sync.MarkSent("ana", store.Sync.NextPush("ana")!.Rows);
        Clock.Advance(TimeSpan.FromMinutes(5));

        store.Checklist.DeleteSection(work.Id, home.Id);
        // While the items cannot be written, the section is not deleted either.
        Sql("ALTER TABLE OneOffItem RENAME TO Hidden");
        Assert.ThrowsAny<Exception>(store.Save);
        Assert.Equal(0L, Sql("SELECT COUNT(*) FROM Section WHERE IsDeleted = 1"));
        Assert.Equal(1L, Sql($"SELECT COUNT(*) FROM RoutineItem WHERE SectionId = '{work.Id.ToString().ToUpperInvariant()}'"));
        Sql("ALTER TABLE Hidden RENAME TO OneOffItem");
        store.Save();

        // The section is marked, not removed, and only the two fields of each moved item changed.
        Assert.Equal(1L, Sql("SELECT COUNT(*) FROM Section WHERE IsDeleted = 1"));
        Assert.Equal(["Home: [ ] Water the plants, [ ] Call the bank, [ ] Guitar 30 min"], ChecklistStore.Load(Open()).Checklist.GetToday().Sections.Select(Describe));
        var waiting = store.Sync.NextPush("ana")!.Rows;
        Assert.Equal([nameof(OneOffItem), nameof(RoutineItem), nameof(Section)], waiting.Select(r => r.Table.Name).Order());
        Assert.True(waiting.Single(r => r.Id == work.Id).IsDeleted);
        Assert.All(waiting.Where(r => r.Id == call.Id || r.Id == guitar.Id), row =>
            Assert.Equal(
                [nameof(OneOffItem.SectionId), nameof(OneOffItem.SortOrder)],
                row.Fields.Where(f => f.Value.ChangedAtUtc == UtcNow).Select(f => f.Key).Order()));
    }

    [Fact]
    public void An_item_that_a_second_copy_added_to_a_section_deleted_here_is_kept_without_a_section()
    {
        var first = ChecklistStore.Load(Open());
        var work = first.Checklist.AddSection("Work");
        var home = first.Checklist.AddSection("Home");
        first.Checklist.AddOneOffItem(Dec22, work.Id, "Call the bank");
        first.Save();
        var second = ChecklistStore.Load(Open());

        second.Checklist.AddOneOffItem(Dec22, work.Id, "Write report");
        second.Save();
        first.Checklist.DeleteSection(work.Id, home.Id);
        first.Save();

        Assert.Equal(["No section: [ ] Write report", "Home: [ ] Call the bank"], ChecklistStore.Load(Open()).Checklist.GetToday().Sections.Select(Describe));
    }

    [Fact]
    public void A_failed_save_is_tried_again_by_the_next_save()
    {
        var store = ChecklistStore.Load(Open());
        var work = store.Checklist.AddSection("Work");
        store.Save();
        Sql("ALTER TABLE OneOffItem RENAME TO Hidden");
        store.Checklist.AddOneOffItem(Dec22, work.Id, "Call the bank");
        store.Checklist.AddSection("Home");

        Assert.ThrowsAny<Exception>(store.Save);
        Assert.Equal(1L, Sql("SELECT COUNT(*) FROM Section"));

        Sql("ALTER TABLE Hidden RENAME TO OneOffItem");
        store.Save();

        Assert.Equal(["Work: [ ] Call the bank", "Home: "], ChecklistStore.Load(Open()).Checklist.GetToday().Sections.Select(Describe));
    }

    [Fact]
    public void Moving_a_section_keeps_the_name_a_second_copy_gave_it()
    {
        var database = Open();
        var first = ChecklistStore.Load(database);
        var work = first.Checklist.AddSection("Work");
        first.Checklist.AddSection("Home");
        first.Save();
        var second = ChecklistStore.Load(Open());

        Clock.Advance(TimeSpan.FromMinutes(5));
        first.Checklist.RenameSection(work.Id, "Day job");
        first.Save();
        var renamed = UtcNow;
        Clock.Advance(TimeSpan.FromMinutes(5));
        second.Checklist.MoveSectionDown(work.Id);
        second.Save();

        Assert.Equal(["Home", "Day job"], ChecklistStore.Load(Open()).Checklist.GetToday().Sections.Select(s => s.Name));
        Assert.Equal(renamed, NameChangedAt(database, work.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Removing_a_routine_item_from_today_keeps_the_done_state_a_second_copy_gave_it(bool doneBefore)
    {
        var first = ChecklistStore.Load(Open());
        var guitar = first.Checklist.AddRoutineItem(Dec22, first.Checklist.AddSection("Home").Id, "Guitar");
        if (doneBefore)
        {
            first.Checklist.SetDone(Dec22, ItemKind.Routine, guitar.Id, true);
        }

        first.Save();
        var second = ChecklistStore.Load(Open());

        first.Checklist.SetDone(Dec22, ItemKind.Routine, guitar.Id, !doneBefore);
        first.Save();
        second.Checklist.RemoveRoutineItemFromDay(Dec22, guitar.Id);
        second.Save();

        var check = Assert.Single(ChecklistStore.Load(Open()).Checklist.RoutineChecks);
        Assert.True(check.IsRemoved);
        Assert.Equal(!doneBefore, check.IsDone);
        Assert.Equal(doneBefore ? (DateTime?)null : UtcNow, check.DoneAtUtc);
    }

    [Fact]
    public void Two_copies_can_change_the_timer_setup_and_the_done_state_of_one_item()
    {
        var first = ChecklistStore.Load(Open());
        var work = first.Checklist.AddSection("Work").Id;
        var call = first.Checklist.AddOneOffItem(Dec22, work, "Call the bank", TimerSetup.Countdown(15));
        var notes = first.Checklist.AddOneOffItem(Dec22, work, "Write release notes", TimerSetup.Countdown(15));
        first.Save();
        var second = ChecklistStore.Load(Open());

        first.Checklist.SetTimerSetup(Dec22, ItemKind.OneOff, call.Id, TimerSetup.Countdown(30));
        first.Checklist.SetDone(Dec22, ItemKind.OneOff, notes.Id, true);
        first.Save();
        second.Checklist.SetDone(Dec22, ItemKind.OneOff, call.Id, true);
        second.Checklist.SetTimerSetup(Dec22, ItemKind.OneOff, notes.Id, TimerSetup.Countdown(30));
        second.Save();

        Assert.Equal(
            ["Work: [x] Call the bank 30 min, [x] Write release notes 30 min"],
            ChecklistStore.Load(Open()).Checklist.GetToday().Sections.Select(Describe));
    }

    [Fact]
    public void Collapsed_sections_are_remembered_after_a_restart_and_are_not_part_of_the_synced_rows()
    {
        var database = Open();
        var store = ChecklistStore.Load(database);
        var work = store.Checklist.AddSection("Work");
        var home = store.Checklist.AddSection("Home");
        store.Save();
        var saved = UtcNow;
        Clock.Advance(TimeSpan.FromMinutes(5));

        store.SetCollapsed(work.Id, true);
        store.SetCollapsed(work.Id, true);
        store.SetCollapsed(home.Id, true);
        store.SetCollapsed(home.Id, false);
        store.SetCollapsed(home.Id, false);

        Assert.True(store.IsCollapsed(work.Id));
        Assert.False(store.IsCollapsed(home.Id));
        var restarted = ChecklistStore.Load(Open());
        Assert.True(restarted.IsCollapsed(work.Id));
        Assert.False(restarted.IsCollapsed(home.Id));
        Assert.Equal(saved, NameChangedAt(database, work.Id));
    }

    [Fact]
    public void Logged_time_is_loaded_for_the_history_and_saving_the_checklist_leaves_it_alone()
    {
        var database = Open();
        var store = ChecklistStore.Load(database);
        var home = store.Checklist.AddSection("Home");
        var guitar = store.Checklist.AddRoutineItem(Dec22, home.Id, "Guitar");
        store.Save();
        using (var context = database.CreateContext())
        {
            // The timer will add these rows. Two entries on one day add up.
            context.TimeEntries.Add(Entry(database, guitar.Id, 1500));
            context.TimeEntries.Add(Entry(database, guitar.Id, 300));
            context.SaveChanges();
        }

        var loaded = ChecklistStore.Load(Open());

        var item = Assert.Single(loaded.Checklist.GetToday().Sections.Single().Items);
        Assert.Equal(1800, item.LoggedSeconds);
        Assert.Equal(new RoutineStreak(0, 1800), item.Streak);
        Assert.Equal(2, loaded.Checklist.TimeEntries.Count);

        loaded.Checklist.RenameSection(home.Id, "House");
        loaded.Checklist.SetDone(Dec22, ItemKind.Routine, guitar.Id, true);
        loaded.Save();

        Assert.Equal(2L, Sql("SELECT COUNT(*) FROM TimeEntry WHERE IsDeleted = 0"));
        Assert.Equal(new RoutineStreak(1, 1800), ChecklistStore.Load(Open()).Checklist.GetToday().Sections.Single().Items.Single().Streak);

        TimeEntry Entry(RomaDatabase device, Guid itemId, int seconds) => new()
        {
            Id = Guid.NewGuid(),
            ItemId = itemId,
            ItemKind = ItemKind.Routine,
            Day = Dec22,
            StartedAtUtc = UtcNow,
            EndedAtUtc = UtcNow.AddSeconds(seconds),
            Seconds = seconds,
            DeviceId = device.DeviceId,
            Finished = true,
        };
    }

    [Fact]
    public void Rows_that_cannot_be_read_are_reported_with_the_database_path()
    {
        var database = Open();
        Sql("DROP TABLE Section");

        var error = Assert.Throws<RomaDatabaseException>(() => ChecklistStore.Load(database));

        Assert.Contains(DbPath, error.Message);
    }

    private static string Describe(DaySection section) =>
        $"{section.Name}: {string.Join(", ", section.Items.Select(i => $"{(i.IsDone ? "[x]" : "[ ]")} {i.Title}{(i.TimerSetup is { } setup ? " " + setup.Describe() : "")}"))}";

    private static DateTime NameChangedAt(RomaDatabase database, Guid sectionId)
    {
        using var context = database.CreateContext();
        var clock = context.Sections.Where(s => s.Id == sectionId).Select(s => EF.Property<Dictionary<string, DateTime>>(s, SyncColumns.FieldClock)).Single();
        return clock[nameof(Section.Name)];
    }
}
