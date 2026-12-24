using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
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
