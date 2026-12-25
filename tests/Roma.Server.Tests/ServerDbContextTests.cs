using Microsoft.EntityFrameworkCore;
using Npgsql;
using Roma.Core.Days;
using Roma.Core.Timers;
using Roma.Data;
using Xunit;

namespace Roma.Server.Tests;

public class ServerDbContextTests : PostgresDatabase
{
    private static readonly Guid Ada = Guid.NewGuid();
    private static readonly Guid Ben = Guid.NewGuid();
    private static readonly Guid Laptop = Guid.NewGuid();
    private static readonly DateOnly Dec22 = new(2026, 12, 22);
    private static readonly DateTime Start = new DateTime(2026, 12, 23, 4, 59, 59, DateTimeKind.Utc).AddMicroseconds(123456);

    // .NET counts in tenths of a microsecond, which a Postgres timestamp cannot hold.
    private static readonly Dictionary<string, DateTime> Clock = new() { ["Title"] = Start.AddTicks(7), ["SortOrder"] = Start };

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
        Id = Guid.NewGuid(), SectionId = Work.Id, Title = "Call the bank", SortOrder = 1, Day = Dec22,
    };

    private static readonly TimerRun Run = new()
    {
        Id = Guid.NewGuid(), ItemId = Guitar.Id, ItemKind = ItemKind.Routine, DeviceId = Laptop, Setup = TimerSetup.Countdown(30),
        StartedAtUtc = Start, PhaseIndex = 1, PhaseEndsAtUtc = Start.AddMinutes(30), PausedAtUtc = Start.AddMinutes(5),
        PausedTotalSeconds = 12, State = TimerRunState.Paused,
    };

    private static readonly TimeEntry Entry = new()
    {
        Id = Guid.NewGuid(), ItemId = Call.Id, ItemKind = ItemKind.OneOff, Day = Dec22, StartedAtUtc = Start,
        EndedAtUtc = Start.AddMinutes(30), Seconds = 1800, DeviceId = Laptop, Finished = true,
    };

    private static void Add(ServerDbContext context, Guid user, object row, long? version = 1, bool deleted = false)
    {
        var entry = context.Entry(row);
        entry.Property(ServerDbContext.UserId).CurrentValue = user;
        entry.Property(SyncColumns.DeviceId).CurrentValue = Laptop;
        entry.Property(SyncColumns.IsDeleted).CurrentValue = deleted;
        entry.Property(SyncColumns.ServerVersion).CurrentValue = version;
        entry.Property(SyncColumns.FieldClock).CurrentValue = Clock;
        entry.Property(ServerDbContext.FieldDevices).CurrentValue = Clock.ToDictionary(c => c.Key, _ => Laptop);
        entry.State = EntityState.Added;
    }

    private Task Save(Guid user, params object[] rows) => Use(context =>
    {
        foreach (var row in rows)
        {
            Add(context, user, row);
        }

        return context.SaveChangesAsync(Cancel);
    });

    [Fact]
    public Task The_migrations_match_the_model() => Use(context =>
    {
        Assert.False(context.Database.HasPendingModelChanges());
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Every_table_gives_back_the_rows_it_was_given()
    {
        await Save(Ada, Work, Guitar, GuitarCheck, Call, Run, Entry);

        await Use(async context =>
        {
            Assert.Equal(Work, await context.Set<Section>().SingleAsync(Cancel));
            Assert.Equal(Guitar, await context.Set<RoutineItem>().SingleAsync(Cancel));
            Assert.Equal(GuitarCheck, await context.Set<RoutineCheck>().SingleAsync(Cancel));
            Assert.Equal(Call, await context.Set<OneOffItem>().SingleAsync(i => i.Day <= Dec22, Cancel));
            Assert.Equal(Run, await context.Set<TimerRun>().SingleAsync(Cancel));
            Assert.Equal(Entry, await context.Set<TimeEntry>().SingleAsync(Cancel));
        });
    }

    [Fact]
    public async Task The_sync_columns_are_kept_as_given_and_the_clock_keeps_full_precision()
    {
        await Use(context =>
        {
            Add(context, Ada, Guitar, version: 42, deleted: true);
            return context.SaveChangesAsync(Cancel);
        });

        await Use(async context =>
        {
            Assert.Empty(await context.Set<RoutineItem>().ToListAsync(Cancel));
            var row = context.Entry(await context.Set<RoutineItem>().IgnoreQueryFilters().SingleAsync(Cancel));
            Assert.Equal(Ada, row.Property(ServerDbContext.UserId).CurrentValue);
            Assert.Equal(Laptop, row.Property(SyncColumns.DeviceId).CurrentValue);
            Assert.Equal(42L, row.Property(SyncColumns.ServerVersion).CurrentValue);
            Assert.Equal(Clock, row.Property(SyncColumns.FieldClock).CurrentValue);
        });
    }

    [Fact]
    public async Task A_row_time_is_cut_to_a_whole_microsecond()
    {
        await Save(Ada, GuitarCheck with { DoneAtUtc = Start.AddTicks(7) });

        await Use(async context =>
            Assert.Equal(Start, (await context.Set<RoutineCheck>().SingleAsync(Cancel)).DoneAtUtc));
    }

    [Fact]
    public async Task Two_accounts_can_hold_rows_with_the_same_id()
    {
        await Save(Ada, Work, GuitarCheck);
        await Save(Ben, Work with { Name = "Ben's work" }, GuitarCheck);

        await Use(async context =>
        {
            Assert.Equal(2, await context.Set<RoutineCheck>().CountAsync(Cancel));
            Assert.Equal("Work", (await context.Set<Section>().SingleAsync(s => EF.Property<Guid>(s, ServerDbContext.UserId) == Ada, Cancel)).Name);
        });
    }

    [Fact]
    public async Task One_account_cannot_hold_two_checks_for_the_same_item_and_day()
    {
        await Save(Ada, GuitarCheck);

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => Save(Ada, GuitarCheck with { Id = Guid.NewGuid() }));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    [Fact]
    public Task A_row_without_a_server_version_is_refused() => Use(async context =>
    {
        Add(context, Ada, Work, version: null);

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(Cancel));
        Assert.Empty(await context.Set<Section>().AsNoTracking().ToListAsync(Cancel));
    });
}
