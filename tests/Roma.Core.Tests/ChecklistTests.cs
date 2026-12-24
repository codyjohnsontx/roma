using Roma.Core.Days;
using Xunit;

namespace Roma.Core.Tests;

public class ChecklistTests
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);
    private static readonly DateOnly Dec23 = new(2026, 12, 23);
    private static readonly DateOnly Dec24 = new(2026, 12, 24);

    private readonly TestClock _clock = TestClock.At(2026, 12, 22);
    private readonly Checklist _list;
    private readonly Section _work;

    public ChecklistTests()
    {
        _list = new Checklist(_clock);
        _work = _list.AddSection("Work");
    }

    private void NextDay() => _clock.Advance(TimeSpan.FromDays(1));

    private static DayItem Item(DayList day, Guid id) => day.Sections.SelectMany(s => s.Items).Single(i => i.Id == id);

    private static bool Shows(DayList day, Guid id) => day.Sections.SelectMany(s => s.Items).Any(i => i.Id == id);

    [Fact]
    public void Today_is_the_local_date_not_the_utc_date()
    {
        // 23:30 in UTC-6 is already the next day in UTC.
        var clock = TestClock.At(2026, 12, 22, 23, 30);
        var list = new Checklist(clock);

        Assert.Equal(Dec22, list.Today);
        Assert.Equal(Dec23, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
    }

    [Fact]
    public void A_new_day_starts_at_4_AM_local_time()
    {
        _clock.Now = new DateTimeOffset(2026, 12, 23, 3, 59, 59, TimeSpan.FromHours(-6));
        Assert.Equal(Dec22, _list.Today);
        Assert.False(_list.IsReadOnly(Dec22));
        Assert.True(_list.IsReadOnly(Dec23));

        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(Dec23, _list.Today);
        Assert.True(_list.IsReadOnly(Dec22));
        Assert.Equal(Dec23, _list.GetToday().Day);
    }

    [Fact]
    public void Checking_off_an_item_after_midnight_but_before_4_AM_counts_for_the_day_before()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar");
        _clock.Now = new DateTimeOffset(2026, 12, 23, 0, 30, 0, TimeSpan.FromHours(-6));

        _list.SetDone(_list.Today, ItemKind.Routine, guitar.Id, true);

        var check = Assert.Single(_list.RoutineChecks);
        Assert.Equal(Dec22, check.Day);
        Assert.True(Item(_list.GetDay(Dec22), guitar.Id).IsDone);
        Assert.Throws<DayIsReadOnlyException>(() => _list.SetDone(Dec23, ItemKind.Routine, guitar.Id, true));

        _clock.Now = new DateTimeOffset(2026, 12, 23, 4, 0, 0, TimeSpan.FromHours(-6));
        Assert.False(Item(_list.GetToday(), guitar.Id).IsDone);
    }

    [Fact]
    public void Routine_items_appear_fresh_every_day()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Practice Guitar 30 minutes");
        _list.SetDone(Dec22, ItemKind.Routine, guitar.Id, true);
        Assert.True(Item(_list.GetToday(), guitar.Id).IsDone);

        NextDay();

        var item = Item(_list.GetToday(), guitar.Id);
        Assert.False(item.IsDone);
        Assert.False(item.IsCarriedOver);
        Assert.True(Item(_list.GetDay(Dec22), guitar.Id).IsDone);
    }

    [Fact]
    public void Routine_items_do_not_show_before_the_day_they_were_added()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar");

        Assert.False(Shows(_list.GetDay(Dec22.AddDays(-1)), guitar.Id));
    }

    [Fact]
    public void Routine_checks_are_made_only_when_a_day_is_touched()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar");
        NextDay();
        NextDay();

        Assert.Empty(_list.RoutineChecks);

        _list.SetDone(Dec24, ItemKind.Routine, guitar.Id, true);

        var check = Assert.Single(_list.RoutineChecks);
        Assert.Equal(guitar.Id, check.RoutineItemId);
        Assert.Equal(Dec24, check.Day);
        Assert.Equal(RoutineCheck.IdFor(guitar.Id, Dec24), check.Id);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, check.DoneAtUtc);
    }

    [Fact]
    public void Unchecking_a_routine_item_keeps_its_row_and_clears_the_done_time()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar");
        _list.SetDone(Dec22, ItemKind.Routine, guitar.Id, true);
        _list.SetDone(Dec22, ItemKind.Routine, guitar.Id, false);

        var check = Assert.Single(_list.RoutineChecks);
        Assert.False(check.IsDone);
        Assert.Null(check.DoneAtUtc);
        Assert.False(Item(_list.GetToday(), guitar.Id).IsDone);
    }

    [Fact]
    public void One_off_items_belong_to_their_day()
    {
        var call = _list.AddOneOffItem(Dec22, _work.Id, "Call the bank");

        Assert.False(Shows(_list.GetDay(Dec22.AddDays(-1)), call.Id));
        var item = Item(_list.GetToday(), call.Id);
        Assert.Equal(ItemKind.OneOff, item.Kind);
        Assert.False(item.IsCarriedOver);
    }

    [Fact]
    public void A_one_off_item_done_on_its_day_does_not_carry_over()
    {
        var call = _list.AddOneOffItem(Dec22, _work.Id, "Call the bank");
        _list.SetDone(Dec22, ItemKind.OneOff, call.Id, true);

        NextDay();

        Assert.False(Shows(_list.GetToday(), call.Id));
        Assert.True(Item(_list.GetDay(Dec22), call.Id).IsDone);
    }

    [Fact]
    public void Unfinished_one_off_items_carry_over_until_done_without_copying_rows()
    {
        var call = _list.AddOneOffItem(Dec22, _work.Id, "Call the bank");

        NextDay();
        var dec23 = Item(_list.GetToday(), call.Id);
        Assert.True(dec23.IsCarriedOver);
        Assert.Equal(1, dec23.CarriedDays);

        NextDay();
        var dec24 = Item(_list.GetToday(), call.Id);
        Assert.Equal(2, dec24.CarriedDays);
        Assert.Single(_list.OneOffItems);

        _list.SetDone(Dec24, ItemKind.OneOff, call.Id, true);

        Assert.Equal(Dec24, Assert.Single(_list.OneOffItems).DoneOn);
        Assert.True(Item(_list.GetToday(), call.Id).IsDone);
        // The days it was carried through still show it unfinished.
        Assert.False(Item(_list.GetDay(Dec22), call.Id).IsDone);
        Assert.False(Item(_list.GetDay(Dec23), call.Id).IsDone);

        NextDay();
        Assert.False(Shows(_list.GetToday(), call.Id));
    }

    [Fact]
    public void Unchecking_a_one_off_item_today_carries_it_over_again()
    {
        var call = _list.AddOneOffItem(Dec22, _work.Id, "Call the bank");
        _list.SetDone(Dec22, ItemKind.OneOff, call.Id, true);
        _list.SetDone(Dec22, ItemKind.OneOff, call.Id, false);

        NextDay();

        Assert.True(Item(_list.GetToday(), call.Id).IsCarriedOver);
    }

    [Fact]
    public void Deleting_a_one_off_item_removes_it_from_every_day()
    {
        var call = _list.AddOneOffItem(Dec22, _work.Id, "Call the bank");
        NextDay();

        _list.DeleteOneOffItem(Dec23, call.Id);

        Assert.Empty(_list.OneOffItems);
        Assert.False(Shows(_list.GetToday(), call.Id));
        Assert.False(Shows(_list.GetDay(Dec22), call.Id));
    }

    [Fact]
    public void Removing_a_routine_item_from_today_only_keeps_it_on_other_days()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar");
        NextDay();

        _list.RemoveRoutineItemFromDay(Dec23, guitar.Id);

        Assert.False(Shows(_list.GetToday(), guitar.Id));
        Assert.True(Shows(_list.GetDay(Dec22), guitar.Id));
        Assert.True(Assert.Single(_list.RoutineChecks).IsRemoved);
        Assert.Null(_list.RoutineItems.Single().EndsOn);

        NextDay();
        Assert.True(Shows(_list.GetToday(), guitar.Id));
    }

    [Fact]
    public void Stopping_a_routine_item_repeating_keeps_it_on_past_days()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar");
        _list.SetDone(Dec22, ItemKind.Routine, guitar.Id, true);
        NextDay();
        NextDay();

        _list.StopRepeating(Dec24, guitar.Id);

        Assert.Equal(Dec23, _list.RoutineItems.Single().EndsOn);
        Assert.False(Shows(_list.GetToday(), guitar.Id));
        Assert.True(Item(_list.GetDay(Dec22), guitar.Id).IsDone);
        Assert.True(Shows(_list.GetDay(Dec23), guitar.Id));

        NextDay();
        Assert.False(Shows(_list.GetToday(), guitar.Id));
    }

    [Fact]
    public void Stopping_a_routine_item_on_its_first_day_hides_it_on_every_day()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar");
        _list.SetDone(Dec22, ItemKind.Routine, guitar.Id, true);

        _list.StopRepeating(Dec22, guitar.Id);

        Assert.Equal(Dec22.AddDays(-1), Assert.Single(_list.RoutineItems).EndsOn);
        Assert.False(Shows(_list.GetDay(Dec22.AddDays(-1)), guitar.Id));
        Assert.False(Shows(_list.GetToday(), guitar.Id));
        Assert.False(Shows(_list.GetDay(Dec23), guitar.Id));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Past_and_future_days_are_read_only(int daysFromToday)
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar", TimerSetup.Countdown(30));
        var call = _list.AddOneOffItem(Dec22, _work.Id, "Call the bank", TimerSetup.Countdown(15));
        NextDay();
        var day = Dec23.AddDays(daysFromToday);

        var shown = _list.GetDay(day);
        Assert.True(shown.IsReadOnly);
        Assert.True(Shows(shown, guitar.Id));
        Assert.True(Shows(shown, call.Id));
        Assert.False(_list.GetToday().IsReadOnly);

        Assert.Throws<DayIsReadOnlyException>(() => _list.SetDone(day, ItemKind.Routine, guitar.Id, true));
        Assert.Throws<DayIsReadOnlyException>(() => _list.SetDone(day, ItemKind.OneOff, call.Id, true));
        Assert.Throws<DayIsReadOnlyException>(() => _list.AddRoutineItem(day, _work.Id, "New"));
        Assert.Throws<DayIsReadOnlyException>(() => _list.AddOneOffItem(day, _work.Id, "New"));
        Assert.Throws<DayIsReadOnlyException>(() => _list.DeleteOneOffItem(day, call.Id));
        Assert.Throws<DayIsReadOnlyException>(() => _list.RemoveRoutineItemFromDay(day, guitar.Id));
        Assert.Throws<DayIsReadOnlyException>(() => _list.StopRepeating(day, guitar.Id));
        Assert.Throws<DayIsReadOnlyException>(() => _list.SetTimerSetup(day, ItemKind.Routine, guitar.Id, null));
        Assert.Throws<DayIsReadOnlyException>(() => _list.SetTimerSetup(day, ItemKind.OneOff, call.Id, null));

        Assert.Equal(guitar, Assert.Single(_list.RoutineItems));
        Assert.Equal(call, Assert.Single(_list.OneOffItems));
        Assert.Empty(_list.RoutineChecks);
    }

    [Fact]
    public void A_day_shown_before_4_AM_is_read_only_after_it()
    {
        _clock.Now = new DateTimeOffset(2026, 12, 23, 3, 59, 0, TimeSpan.FromHours(-6));
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar");
        var shown = _list.GetToday();

        _clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Throws<DayIsReadOnlyException>(() => _list.SetDone(shown.Day, ItemKind.Routine, guitar.Id, true));
        _list.SetDone(_list.Today, ItemKind.Routine, guitar.Id, true);
        Assert.True(Item(_list.GetToday(), guitar.Id).IsDone);
    }

    [Fact]
    public void Acting_on_an_item_not_on_that_day_is_refused()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar");
        var call = _list.AddOneOffItem(Dec22, _work.Id, "Call the bank");
        _list.SetDone(Dec22, ItemKind.OneOff, call.Id, true);
        _list.RemoveRoutineItemFromDay(Dec22, guitar.Id);
        NextDay();
        _list.StopRepeating(Dec23, guitar.Id);
        NextDay();

        Assert.Throws<InvalidOperationException>(() => _list.SetDone(Dec24, ItemKind.Routine, guitar.Id, true));
        Assert.Throws<InvalidOperationException>(() => _list.SetDone(Dec24, ItemKind.OneOff, call.Id, false));
        Assert.Throws<InvalidOperationException>(() => _list.DeleteOneOffItem(Dec24, call.Id));
        Assert.Throws<InvalidOperationException>(() => _list.StopRepeating(Dec24, guitar.Id));
        Assert.Throws<InvalidOperationException>(() => _list.SetTimerSetup(Dec24, ItemKind.Routine, guitar.Id, null));
        Assert.Throws<InvalidOperationException>(() => _list.SetTimerSetup(Dec24, ItemKind.OneOff, call.Id, null));
    }

    [Fact]
    public void Sections_are_named_and_kept_in_order()
    {
        var home = _list.AddSection("  Home ");
        var health = _list.AddSection("Health");

        Assert.Equal("Home", home.Name);
        Assert.Equal(["Work", "Home", "Health"], _list.GetToday().Sections.Select(s => s.Name));

        _list.RenameSection(home.Id, "House");
        Assert.True(_list.MoveSectionUp(health.Id));
        Assert.Equal(["Work", "Health", "House"], _list.GetToday().Sections.Select(s => s.Name));

        Assert.True(_list.MoveSectionDown(_work.Id));
        Assert.Equal(["Health", "Work", "House"], _list.GetToday().Sections.Select(s => s.Name));

        Assert.False(_list.MoveSectionUp(health.Id));
        Assert.False(_list.MoveSectionDown(home.Id));
        Assert.Equal(["Health", "Work", "House"], _list.GetToday().Sections.Select(s => s.Name));
    }

    [Fact]
    public void Sections_are_shared_by_every_day()
    {
        _list.AddSection("Home");
        NextDay();
        _list.RenameSection(_work.Id, "Job");

        Assert.Equal(["Job", "Home"], _list.GetDay(Dec22).Sections.Select(s => s.Name));
        Assert.Equal(["Job", "Home"], _list.GetToday().Sections.Select(s => s.Name));
    }

    [Fact]
    public void Sections_that_share_a_sort_order_still_move()
    {
        // Two computers can each add a section with the same sort order before they sync.
        var a = new Section { Id = Guid.NewGuid(), Name = "A", SortOrder = 1 };
        var b = new Section { Id = Guid.NewGuid(), Name = "B", SortOrder = 1 };
        var list = new Checklist(_clock, [a, b], [], [], []);

        Assert.Equal(["A", "B"], list.GetToday().Sections.Select(s => s.Name));
        Assert.True(list.MoveSectionUp(b.Id));
        Assert.Equal(["B", "A"], list.GetToday().Sections.Select(s => s.Name));
    }

    [Fact]
    public void Section_and_item_names_cannot_be_blank()
    {
        Assert.Throws<ArgumentException>(() => _list.AddSection("  "));
        Assert.Throws<ArgumentException>(() => _list.RenameSection(_work.Id, ""));
        Assert.Throws<ArgumentException>(() => _list.AddRoutineItem(Dec22, _work.Id, " "));
        Assert.Throws<ArgumentException>(() => _list.AddOneOffItem(Dec22, _work.Id, ""));
    }

    [Fact]
    public void Items_need_an_existing_section()
    {
        Assert.Throws<KeyNotFoundException>(() => _list.AddRoutineItem(Dec22, Guid.NewGuid(), "Guitar"));
        Assert.Throws<KeyNotFoundException>(() => _list.AddOneOffItem(Dec22, Guid.NewGuid(), "Call"));
    }

    [Fact]
    public void Items_keep_the_order_they_were_added_in_across_both_kinds()
    {
        var home = _list.AddSection("Home");
        var a = _list.AddRoutineItem(Dec22, _work.Id, "A");
        var b = _list.AddOneOffItem(Dec22, _work.Id, "B");
        var c = _list.AddRoutineItem(Dec22, _work.Id, "C");
        var d = _list.AddOneOffItem(Dec22, home.Id, "D");

        var today = _list.GetToday();
        Assert.Equal([a.Id, b.Id, c.Id], today.Sections[0].Items.Select(i => i.Id));
        Assert.Equal([d.Id], today.Sections[1].Items.Select(i => i.Id));
    }

    [Fact]
    public void Day_and_section_counts_show_progress()
    {
        var home = _list.AddSection("Home");
        var a = _list.AddRoutineItem(Dec22, _work.Id, "A");
        _list.AddOneOffItem(Dec22, _work.Id, "B");
        var c = _list.AddOneOffItem(Dec22, home.Id, "C");
        _list.SetDone(Dec22, ItemKind.Routine, a.Id, true);
        _list.SetDone(Dec22, ItemKind.OneOff, c.Id, true);

        var today = _list.GetToday();
        Assert.Equal(2, today.DoneCount);
        Assert.Equal(3, today.TotalCount);
        Assert.Equal(1, today.Sections[0].DoneCount);
        Assert.Equal(2, today.Sections[0].Items.Count);
    }

    [Fact]
    public void Items_remember_their_timer_setup()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar", TimerSetup.Countdown(30));
        var report = _list.AddOneOffItem(Dec22, _work.Id, "Report");

        _list.SetTimerSetup(Dec22, ItemKind.OneOff, report.Id, TimerSetup.FocusRounds(25, 5));
        NextDay();

        Assert.Equal(TimerSetup.Countdown(30), Item(_list.GetToday(), guitar.Id).TimerSetup);
        Assert.Equal("4 x 25/5", Item(_list.GetToday(), report.Id).TimerSetup?.Describe());

        _list.SetTimerSetup(Dec23, ItemKind.Routine, guitar.Id, null);
        Assert.Null(_list.RoutineItems.Single().TimerSetup);
        Assert.Throws<InvalidOperationException>(() => _list.SetTimerSetup(Dec23, ItemKind.Routine, Guid.NewGuid(), null));
    }

    [Fact]
    public void Two_computers_make_the_same_routine_check_row()
    {
        var item = new RoutineItem { Id = Guid.NewGuid(), SectionId = _work.Id, Title = "Guitar", SortOrder = 0, StartsOn = Dec22 };
        var first = new Checklist(_clock, _list.Sections, [item], [], []);
        var second = new Checklist(_clock, _list.Sections, [item], [], []);

        first.SetDone(Dec22, ItemKind.Routine, item.Id, true);
        second.RemoveRoutineItemFromDay(Dec22, item.Id);

        Assert.Equal(Assert.Single(first.RoutineChecks).Id, Assert.Single(second.RoutineChecks).Id);
    }

    [Fact]
    public void A_list_loaded_from_saved_rows_shows_the_same_day()
    {
        var guitar = _list.AddRoutineItem(Dec22, _work.Id, "Guitar");
        var call = _list.AddOneOffItem(Dec22, _work.Id, "Call");
        _list.SetDone(Dec22, ItemKind.Routine, guitar.Id, true);
        NextDay();

        var loaded = new Checklist(_clock, _list.Sections, _list.RoutineItems, _list.RoutineChecks, _list.OneOffItems);

        Assert.Equal(_list.GetDay(Dec22), loaded.GetDay(Dec22), DayListComparer.Instance);
        Assert.Equal(_list.GetToday(), loaded.GetToday(), DayListComparer.Instance);
        Assert.True(Item(loaded.GetToday(), call.Id).IsCarriedOver);
    }

    private sealed class DayListComparer : IEqualityComparer<DayList>
    {
        public static readonly DayListComparer Instance = new();

        public bool Equals(DayList? x, DayList? y) =>
            x is not null && y is not null && x.Day == y.Day && x.IsReadOnly == y.IsReadOnly &&
            x.Sections.Count == y.Sections.Count &&
            x.Sections.Zip(y.Sections).All(p => p.First.Id == p.Second.Id && p.First.Name == p.Second.Name && p.First.Items.SequenceEqual(p.Second.Items));

        public int GetHashCode(DayList obj) => obj.Day.GetHashCode();
    }
}
