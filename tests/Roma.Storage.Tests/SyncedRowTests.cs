using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
using Roma.Core.Timers;
using Roma.Data;
using Xunit;

namespace Roma.Storage.Tests;

public class SyncedRowTests : TempDatabase
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);
    private static readonly DateTime Start = new DateTime(2026, 12, 23, 4, 59, 59, DateTimeKind.Utc).AddTicks(1234567);

    private static readonly Section Work = new() { Id = Guid.NewGuid(), Name = "Work", SortOrder = 0 };

    private static readonly RoutineItem Guitar = new()
    {
        Id = Guid.NewGuid(), SectionId = Work.Id, Title = "Guitar", SortOrder = 2,
        TimerSetup = TimerSetup.FocusRounds(25, 5), StartsOn = Dec22, EndsOn = Dec22.AddDays(3),
    };

    private static readonly RoutineCheck GuitarCheck = new()
    {
        Id = RoutineCheck.IdFor(Guitar.Id, Dec22), RoutineItemId = Guitar.Id, Day = Dec22, IsDone = true, DoneAtUtc = Start,
    };

    private static readonly OneOffItem Call = new()
    {
        Id = Guid.NewGuid(), SectionId = Work.Id, Title = "Call the bank", SortOrder = 1, Day = Dec22, DoneOn = Dec22.AddDays(1),
    };

    private static TimerRun Run(Guid deviceId) => new()
    {
        Id = Guid.NewGuid(), ItemId = Guitar.Id, ItemKind = ItemKind.Routine, DeviceId = deviceId, Setup = TimerSetup.Countdown(30),
        StartedAtUtc = Start, PhaseIndex = 1, PhaseEndsAtUtc = Start.AddMinutes(30), PausedAtUtc = Start.AddMinutes(5),
        PausedTotalSeconds = 12, State = TimerRunState.Paused,
    };

    private static TimeEntry Entry(Guid deviceId) => new()
    {
        Id = Guid.NewGuid(), ItemId = Call.Id, ItemKind = ItemKind.OneOff, Day = Dec22, StartedAtUtc = Start,
        EndedAtUtc = Start.AddMinutes(30), Seconds = 1800, DeviceId = deviceId, Finished = true,
    };

    private static void Put(RomaDatabase database, params object[] rows)
    {
        using var context = database.CreateContext();
        foreach (var row in rows)
        {
            context.Put(row);
        }

        context.SaveChanges();
    }

    private static void Delete(RomaDatabase database, object row)
    {
        using var context = database.CreateContext();
        context.Delete(row);
        context.SaveChanges();
    }

    private static T Column<T>(RomaDatabase database, object row, string name)
    {
        using var context = database.CreateContext();
        var id = (Guid)row.GetType().GetProperty("Id")!.GetValue(row)!;
        return row switch
        {
            Section => Read<Section>(),
            RoutineItem => Read<RoutineItem>(),
            RoutineCheck => Read<RoutineCheck>(),
            OneOffItem => Read<OneOffItem>(),
            TimerRun => Read<TimerRun>(),
            _ => Read<TimeEntry>(),
        };

        T Read<TRow>() where TRow : class =>
            context.Set<TRow>().IgnoreQueryFilters().Where(r => EF.Property<Guid>(r, "Id") == id).Select(r => EF.Property<T>(r, name)).Single();
    }

    private static Dictionary<string, DateTime> FieldClock(RomaDatabase database, object row) =>
        Column<Dictionary<string, DateTime>>(database, row, SyncColumns.FieldClock);

    [Fact]
    public void Every_table_keeps_its_rows_after_a_restart()
    {
        var database = Open();
        var run = Run(database.DeviceId);
        var entry = Entry(database.DeviceId);
        Put(database, Work, Guitar, GuitarCheck, Call, run, entry);

        using var context = Open().CreateContext();

        Assert.Equal(Work, context.Sections.Single());
        Assert.Equal(Guitar, context.RoutineItems.Single());
        Assert.Equal(GuitarCheck, context.RoutineChecks.Single());
        Assert.Equal(Call, context.OneOffItems.Single());
        Assert.Equal(run, context.TimerRuns.Single());
        Assert.Equal(entry, context.TimeEntries.Single());
    }

    [Fact]
    public void Times_come_back_as_the_same_UTC_time_and_days_as_the_same_local_date()
    {
        Put(Open(), GuitarCheck, Call);

        using var context = Open().CreateContext();
        var doneAt = context.RoutineChecks.Single().DoneAtUtc!.Value;

        Assert.Equal(DateTimeKind.Utc, doneAt.Kind);
        Assert.Equal(Start, doneAt);
        Assert.Equal(Dec22, context.OneOffItems.Single(i => i.Day <= Dec22).Day);
        Assert.Equal("2026-12-22", Sql("SELECT Day FROM OneOffItem"));
        Assert.StartsWith("2026-12-23 04:59:59", (string)Sql("SELECT DoneAtUtc FROM RoutineCheck")!);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void A_time_that_is_not_UTC_is_refused(DateTimeKind kind)
    {
        var check = GuitarCheck with { DoneAtUtc = DateTime.SpecifyKind(Start, kind) };

        var error = Assert.ThrowsAny<Exception>(() => Put(Open(), check));

        Assert.Contains("must be UTC", error.ToString());
    }

    [Fact]
    public void A_new_row_gets_this_device_no_server_version_and_a_clock_for_each_filled_field()
    {
        var database = Open();
        Put(database, Work, Guitar, GuitarCheck);

        Assert.Equal(database.DeviceId, Column<Guid>(database, Work, SyncColumns.DeviceId));
        Assert.False(Column<bool>(database, Work, SyncColumns.IsDeleted));
        Assert.Null(Column<long?>(database, Work, SyncColumns.ServerVersion));
        Assert.Equal(new() { ["Name"] = UtcNow, ["SortOrder"] = UtcNow }, FieldClock(database, Work));
        Assert.All(FieldClock(database, Work).Values, t => Assert.Equal(DateTimeKind.Utc, t.Kind));
        Assert.Equal(
            ["EndsOn", "SectionId", "SortOrder", "StartsOn", "TimerSetup", "Title"],
            FieldClock(database, Guitar).Keys.Order(StringComparer.Ordinal));
        // Not removed is the empty state, so it must not later beat a removal made on another computer.
        Assert.DoesNotContain("IsRemoved", FieldClock(database, GuitarCheck).Keys);
    }

    [Fact]
    public void Changing_a_field_moves_only_its_clock_and_the_last_writer()
    {
        var database = Open();
        Put(database, Guitar);
        var added = UtcNow;
        Sql($"UPDATE RoutineItem SET DeviceId = '{Guid.NewGuid().ToString().ToUpperInvariant()}'");
        Clock.Advance(TimeSpan.FromHours(1));

        Put(database, Guitar with { Title = "Practice guitar" });

        var clock = FieldClock(database, Guitar);
        Assert.Equal(UtcNow, clock["Title"]);
        Assert.All(clock.Where(f => f.Key != "Title"), f => Assert.Equal(added, f.Value));
        Assert.Equal(database.DeviceId, Column<Guid>(database, Guitar, SyncColumns.DeviceId));
        Assert.Null(Column<long?>(database, Guitar, SyncColumns.ServerVersion));
    }

    [Fact]
    public void A_timer_setup_can_be_set_changed_and_cleared_as_one_field()
    {
        var database = Open();
        Put(database, Call);
        Assert.DoesNotContain("TimerSetup", FieldClock(database, Call).Keys);

        foreach (var setup in new[] { TimerSetup.Countdown(30), TimerSetup.Countdown(45), TimerSetup.FocusRounds(45, 5), null })
        {
            Clock.Advance(TimeSpan.FromMinutes(1));
            Put(database, Call with { TimerSetup = setup });

            using var context = Open().CreateContext();
            Assert.Equal(setup, context.OneOffItems.Single().TimerSetup);
            Assert.Equal(UtcNow, FieldClock(database, Call)["TimerSetup"]);
            Assert.NotEqual(UtcNow, FieldClock(database, Call)["Title"]);
        }
    }

    [Fact]
    public void Saving_a_row_that_did_not_change_leaves_it_alone()
    {
        var database = Open();
        Put(database, Guitar);
        var before = FieldClock(database, Guitar);
        Clock.Advance(TimeSpan.FromHours(1));

        Put(database, Guitar with { });

        Assert.Equal(before, FieldClock(database, Guitar));
    }

    [Fact]
    public void Deleting_marks_the_row_and_normal_reads_hide_it()
    {
        var database = Open();
        var run = Run(database.DeviceId);
        object[] rows = [Work, Guitar, GuitarCheck, Call, run];
        Put(database, rows);
        var added = UtcNow;
        Clock.Advance(TimeSpan.FromHours(1));

        foreach (var row in rows)
        {
            Delete(database, row);
        }

        using var context = Open().CreateContext();
        Assert.Empty(context.Sections);
        Assert.Empty(context.RoutineItems);
        Assert.Empty(context.RoutineChecks);
        Assert.Empty(context.OneOffItems);
        Assert.Empty(context.TimerRuns);
        Assert.Equal(Work, context.Sections.IgnoreQueryFilters().Single());
        Assert.Equal(Guitar, context.RoutineItems.IgnoreQueryFilters().Single());
        Assert.Equal(Call, context.OneOffItems.IgnoreQueryFilters().Single());
        foreach (var row in rows)
        {
            Assert.True(Column<bool>(database, row, SyncColumns.IsDeleted));
            Assert.Equal(UtcNow, FieldClock(database, row)[SyncColumns.IsDeleted]);
            Assert.All(FieldClock(database, row).Where(f => f.Key != SyncColumns.IsDeleted), f => Assert.Equal(added, f.Value));
        }
    }

    [Fact]
    public void Changing_a_deleted_row_records_the_change_and_keeps_it_deleted()
    {
        var database = Open();
        var run = Run(database.DeviceId);
        object[] rows = [Work, Guitar, GuitarCheck, Call, run];
        Put(database, rows);
        Clock.Advance(TimeSpan.FromHours(1));
        foreach (var row in rows)
        {
            Delete(database, row);
        }

        var deleted = UtcNow;
        Clock.Advance(TimeSpan.FromHours(1));
        (object Row, string Field)[] changes =
        [
            (Work with { Name = "Home" }, "Name"),
            (Guitar with { Title = "Piano" }, "Title"),
            (GuitarCheck with { IsDone = false }, "IsDone"),
            (Call with { Title = "Call the shop" }, "Title"),
            (run with { State = TimerRunState.Stopped }, "State"),
        ];

        foreach (var (row, field) in changes)
        {
            Put(database, row);

            Assert.True(Column<bool>(database, row, SyncColumns.IsDeleted));
            Assert.Equal(UtcNow, FieldClock(database, row)[field]);
            Assert.Equal(deleted, FieldClock(database, row)[SyncColumns.IsDeleted]);
        }

        using var context = database.CreateContext();
        Assert.Empty(context.Sections);
        Assert.Equal("Home", context.Sections.IgnoreQueryFilters().Single().Name);
        Assert.False(context.RoutineChecks.IgnoreQueryFilters().Single().IsDone);
    }

    [Fact]
    public void Deleting_and_changing_a_row_in_one_save_records_both()
    {
        var database = Open();
        Put(database, Work);
        Clock.Advance(TimeSpan.FromHours(1));

        using (var context = database.CreateContext())
        {
            context.Delete(Work);
            context.Put(Work with { Name = "Home" });
            context.SaveChanges();
        }

        Assert.Equal("Home", Column<string>(database, Work, "Name"));
        Assert.True(Column<bool>(database, Work, SyncColumns.IsDeleted));
        Assert.Equal(UtcNow, FieldClock(database, Work)["Name"]);
        Assert.Equal(UtcNow, FieldClock(database, Work)[SyncColumns.IsDeleted]);
    }

    [Fact]
    public void Deleting_a_deleted_row_again_leaves_it_alone()
    {
        var database = Open();
        Put(database, Work);
        Delete(database, Work);
        var before = FieldClock(database, Work);
        var other = Guid.NewGuid();
        Sql($"UPDATE Section SET DeviceId = '{other.ToString().ToUpperInvariant()}'");
        Clock.Advance(TimeSpan.FromHours(1));

        Delete(database, Work);

        Assert.Equal(before, FieldClock(database, Work));
        Assert.Equal(other, Column<Guid>(database, Work, SyncColumns.DeviceId));
    }

    [Fact]
    public void Changing_a_timer_setup_does_not_change_a_setup_shared_with_other_rows()
    {
        var database = Open();
        var shared = TimerSetup.Countdown(30);
        var first = Run(database.DeviceId) with { Setup = shared };
        var second = Run(database.DeviceId) with { Setup = shared };

        using (var context = database.CreateContext())
        {
            context.Put(first);
            context.Put(second);
            context.SaveChanges();
            context.Put(first with { Setup = TimerSetup.FocusRounds(45, 5) });
            context.SaveChanges();
        }

        Assert.Equal(TimerSetup.Countdown(30), shared);
        using var reopened = Open().CreateContext();
        Assert.Equal(TimerSetup.FocusRounds(45, 5), reopened.TimerRuns.Single(r => r.Id == first.Id).Setup);
        Assert.Equal(TimerSetup.Countdown(30), reopened.TimerRuns.Single(r => r.Id == second.Id).Setup);
    }

    [Fact]
    public void A_save_over_a_row_changed_since_it_was_read_fails_and_keeps_the_newer_clock()
    {
        var database = Open();
        Put(database, Work);
        using var stale = database.CreateContext();
        stale.Put(Work with { SortOrder = 5 });
        Clock.Advance(TimeSpan.FromHours(1));
        Put(database, Work with { Name = "Home" });
        var renamed = UtcNow;
        Clock.Advance(TimeSpan.FromHours(1));

        Assert.Throws<DbUpdateConcurrencyException>(() => stale.SaveChanges());

        Assert.Equal(renamed, FieldClock(database, Work)["Name"]);
        Assert.Equal("Home", Column<string>(database, Work, "Name"));
        Assert.Equal(0, Column<int>(database, Work, "SortOrder"));
    }

    [Fact]
    public void A_stale_save_fails_even_when_the_clock_has_not_moved()
    {
        var database = Open();
        Put(database, Work);
        using var stale = database.CreateContext();
        stale.Put(Work with { Name = "Garden" });
        Put(database, Work with { Name = "Home" });

        Assert.Throws<DbUpdateConcurrencyException>(() => stale.SaveChanges());

        Assert.Equal("Home", Column<string>(database, Work, "Name"));
        Assert.Equal(DateTimeKind.Utc, FieldClock(database, Work)["Name"].Kind);
    }

    [Fact]
    public void Changing_a_row_and_then_removing_it_records_both()
    {
        var database = Open();
        Put(database, Work);
        Clock.Advance(TimeSpan.FromHours(1));

        using (var context = database.CreateContext())
        {
            var stored = context.Sections.Single();
            context.Put(Work with { Name = "Home" });
            context.Remove(stored);
            context.SaveChanges();
        }

        Assert.Equal("Home", Column<string>(database, Work, "Name"));
        Assert.True(Column<bool>(database, Work, SyncColumns.IsDeleted));
        Assert.Equal(UtcNow, FieldClock(database, Work)["Name"]);
        Assert.Equal(UtcNow, FieldClock(database, Work)[SyncColumns.IsDeleted]);
    }

    [Fact]
    public async Task Saving_asynchronously_stamps_too()
    {
        var database = Open();
        await using (var context = database.CreateContext())
        {
            context.Put(Work);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(database.DeviceId, Column<Guid>(database, Work, SyncColumns.DeviceId));
        Assert.Equal(UtcNow, FieldClock(database, Work)["Name"]);
    }

    [Fact]
    public void Changing_a_row_that_was_not_loaded_is_refused()
    {
        var database = Open();
        Put(database, Work);
        using var context = database.CreateContext();
        context.Update(Work with { Name = "Home" });

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void A_routine_item_has_one_check_for_a_day()
    {
        var database = Open();
        Put(database, GuitarCheck);

        // The same item and day give the same id, so this changes the row instead of adding one.
        Put(database, new RoutineCheck { Id = RoutineCheck.IdFor(Guitar.Id, Dec22), RoutineItemId = Guitar.Id, Day = Dec22 });
        Put(database, new RoutineCheck { Id = RoutineCheck.IdFor(Guitar.Id, Dec22.AddDays(1)), RoutineItemId = Guitar.Id, Day = Dec22.AddDays(1) });

        using (var context = database.CreateContext())
        {
            Assert.False(context.RoutineChecks.Single(c => c.Day == Dec22).IsDone);
            Assert.Equal(2, context.RoutineChecks.Count());
        }

        Assert.Throws<DbUpdateException>(() => Put(database, GuitarCheck with { Id = Guid.NewGuid() }));
    }

    [Fact]
    public void Only_the_device_that_started_a_timer_writes_its_row()
    {
        var database = Open();
        var other = Guid.NewGuid();
        Assert.Throws<InvalidOperationException>(() => Put(database, Run(other)));
        Assert.Throws<InvalidOperationException>(() => Put(database, Entry(other)));

        var run = Run(database.DeviceId);
        Put(database, run);
        Put(database, run with { State = TimerRunState.Stopped, PausedAtUtc = null });
        Sql($"UPDATE TimerRun SET DeviceId = '{other.ToString().ToUpperInvariant()}'");

        Assert.Throws<InvalidOperationException>(() => Put(database, run with { State = TimerRunState.Finished }));
        Assert.Throws<InvalidOperationException>(() => Delete(database, run));
        Assert.Equal("Stopped", Sql("SELECT State FROM TimerRun"));
    }

    [Fact]
    public void Time_entries_are_only_ever_added()
    {
        var database = Open();
        var entry = Entry(database.DeviceId);
        Put(database, entry);

        Assert.Throws<InvalidOperationException>(() => Put(database, entry with { Seconds = 1 }));
        Assert.Throws<InvalidOperationException>(() => Delete(database, entry));
        using var context = database.CreateContext();
        Assert.Equal(entry, context.TimeEntries.Single());
    }
}
