using Roma.Core.Days;
using Xunit;

namespace Roma.Storage.Tests;

public class ChecklistStoreTests : TempDatabase
{
    [Fact]
    public void A_checklist_survives_a_restart_and_carries_on_the_next_day()
    {
        var store = Open().LoadChecklist();
        var list = store.Checklist;
        var work = list.AddSection("Work");
        var home = list.AddSection("Home");
        var guitar = list.AddRoutineItem(list.Today, home.Id, "Guitar", TimerSetup.Countdown(30));
        var call = list.AddOneOffItem(list.Today, work.Id, "Call the bank");
        store.Save();
        list.MoveSectionUp(home.Id);
        list.SetDone(list.Today, ItemKind.Routine, guitar.Id, true);
        store.Save();

        var reloaded = Open().LoadChecklist().Checklist;

        Assert.Equal(["Home", "Work"], reloaded.GetToday().Sections.Select(s => s.Name));
        Assert.True(reloaded.GetToday().Sections[0].Items.Single().IsDone);

        Clock.Advance(TimeSpan.FromDays(1));
        var tomorrow = Open().LoadChecklist().Checklist.GetToday();
        var routine = tomorrow.Sections[0].Items.Single();
        Assert.False(routine.IsDone);
        Assert.Equal(TimerSetup.Countdown(30), routine.TimerSetup);
        var carried = tomorrow.Sections[1].Items.Single();
        Assert.Equal((call.Id, 1), (carried.Id, carried.CarriedDays));
    }

    [Fact]
    public void A_deleted_item_stays_deleted_but_its_row_is_kept()
    {
        var store = Open().LoadChecklist();
        var list = store.Checklist;
        var call = list.AddOneOffItem(list.Today, list.AddSection("Work").Id, "Call the bank");
        store.Save();

        list.DeleteOneOffItem(list.Today, call.Id);
        store.Save();
        store.Save();

        Assert.Empty(Open().LoadChecklist().Checklist.OneOffItems);
        Assert.Equal(1L, Sql("SELECT IsDeleted FROM OneOffItem"));
    }

    [Fact]
    public void Saving_leaves_rows_added_by_something_else_alone()
    {
        var database = Open();
        var store = database.LoadChecklist();
        var other = database.LoadChecklist();
        other.Checklist.AddSection("Home");
        other.Save();

        store.Checklist.AddSection("Work");
        store.Save();

        Assert.Equal(["Home", "Work"], database.LoadChecklist().Checklist.Sections.Select(s => s.Name).Order());
    }
}
