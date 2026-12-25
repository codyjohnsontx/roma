using System.Data;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Roma.Data;

namespace Roma.Server;

/// <summary>
/// Stores pushes and reads pulls, always for one account: every query filters by it, so another account's row with
/// the same id is never read or changed, and nothing in an answer depends on it.
/// <para>
/// Why a pull never skips a row. A pull remembers the highest version it saw, so a row that shows up later with a
/// lower version would be lost. A Postgres sequence allows that, because a push can take a number and commit after a push
/// with a higher one. Here the counter is in the account's own row instead, and a push locks that row before it does
/// anything else and until it commits. So one account's pushes run one after another, and when a version can be seen,
/// every lower one was committed before it. A pull reads all its tables in one snapshot (repeatable read), so it
/// cannot see a new row in one table and miss an older one in another. Pulls take no lock and never wait for a push.
/// </para>
/// </summary>
public sealed class SyncStore(ServerDbContext database, Accounts accounts, TimeProvider time)
{
    /// <summary>
    /// Once a pull has read this many characters of text from one table, it leaves that table's other rows for the next page.
    /// A row is always read whole, so each table can bring up to one row more than this.
    /// </summary>
    public const int MaxPageText = 1024 * 1024;

    private static readonly MethodInfo LoadTable = typeof(SyncStore).GetMethod(nameof(LoadRows), BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>Merges the rows into the stored ones, all or none.</summary>
    /// <exception cref="SyncException">The push is refused and nothing was stored.</exception>
    public async Task Push(Guid userId, PushRequest push, CancellationToken cancel)
    {
        if (push.Rows.Count > PushRequest.MaxRows)
        {
            throw Refused(SyncErrors.TooLarge, $"A push can have at most {PushRequest.MaxRows} rows.");
        }

        var now = time.GetUtcNow().UtcDateTime;
        var rows = push.Rows.Select(r => r.ToSyncRow()).ToList();
        rows.ForEach(r => Check(r, push.DeviceId, now));

        await using var transaction = await database.Database.BeginTransactionAsync(cancel);
        var user = await CheckAccess(database.Set<User>().FromSql($"""SELECT * FROM "User" WHERE "Id" = {userId} FOR UPDATE"""), cancel);

        foreach (var table in rows.GroupBy(r => r.Table))
        {
            var stored = (await Load(table.Key, userId, cancel, ids: [.. table.Select(r => r.Id)])).Rows.ToDictionary(e => Get<Guid>(e, "Id"));
            foreach (var row in table)
            {
                var entry = stored.GetValueOrDefault(row.Id);
                var before = entry is null ? null : Read(entry);
                if (before is { Table.OneWriter: true } && before.DeviceId != push.DeviceId)
                {
                    throw NotTheWriter(row);
                }

                var merged = SyncMerge.Merge(before, row);
                if (!ReferenceEquals(merged, before))
                {
                    stored[row.Id] = Write(entry, merged, userId, ++user.LastServerVersion);
                }
            }
        }

        await database.SaveChangesAsync(cancel);
        if (rows.Any(r => r.Table.RowType == typeof(TimerRun)))
        {
            // Not the time from before the lock: another timer can end while this push waits.
            await CheckOneTimerRuns(userId, time.GetUtcNow().UtcDateTime, cancel);
        }

        await transaction.CommitAsync(cancel);
    }

    /// <summary>The next rows above a version, oldest first.</summary>
    /// <exception cref="SyncException">The account cannot sync, or never had this version.</exception>
    public async Task<PullReply> Pull(Guid userId, long since, CancellationToken cancel)
    {
        await using var snapshot = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancel);
        var user = await CheckAccess(database.Set<User>().AsNoTracking().Where(u => u.Id == userId), cancel);
        if (since > user.LastServerVersion)
        {
            throw Refused(SyncErrors.UnknownVersion, "This account never had that version.");
        }

        List<EntityEntry> found = [];
        // A table that stopped early can have more rows right after its last one, so the page must end there.
        var end = long.MaxValue;
        foreach (var table in SyncTable.All.Values)
        {
            var (rows, stoppedEarly) = await Load(table, userId, cancel, since);
            found.AddRange(rows);
            end = stoppedEarly ? Math.Min(end, Version(rows[^1])) : end;
        }

        var page = found.Where(e => Version(e) <= end).OrderBy(Version).Take(PullReply.MaxRows).ToList();
        return new PullReply(
            [.. page.Select(e => RowMessage.From(Read(e), Version(e)))],
            page.Count > 0 ? Version(page[^1]) : since,
            found.Count > page.Count || end < long.MaxValue);
    }

    private static SyncException Refused(string error, string message, SyncRow? row = null, string? field = null) =>
        new(new(error, message, row?.Table.Name, row?.Id, field));

    private static SyncException NotTheWriter(SyncRow row) =>
        Refused(SyncErrors.OtherDevice, "Only the device that made this row can send it.", row);

    /// <summary>The checks that need no stored row.</summary>
    private static void Check(SyncRow row, Guid deviceId, DateTime now)
    {
        if (row.Table.OneWriter && row.Fields.Values.Any(f => f.DeviceId != deviceId))
        {
            throw NotTheWriter(row);
        }

        var ahead = row.Fields.FirstOrDefault(f => f.Value.ChangedAtUtc > now + PushRequest.MaxClockLead);
        if (ahead.Key is not null)
        {
            throw Refused(SyncErrors.ClockAhead, "The change time is ahead of the server's clock.", row, ahead.Key);
        }
    }

    /// <summary>Runs for every request, so a person taken off the list, or deleted, gets no data from then on.</summary>
    private async Task<User> CheckAccess(IQueryable<User> query, CancellationToken cancel)
    {
        var user = (await query.ToListAsync(cancel)).SingleOrDefault();
        return user is not null && await accounts.IsAllowed(user.Email, cancel)
            ? user
            : throw Refused(SyncErrors.NotAllowed, "This account cannot use Roma.");
    }

    private async Task CheckOneTimerRuns(Guid userId, DateTime now, CancellationToken cancel)
    {
        var runs = await database.Set<TimerRun>().AsNoTracking()
            .Where(r => EF.Property<Guid>(r, ServerDbContext.UserId) == userId && r.State == TimerRunState.Running)
            .ToListAsync(cancel);
        if (runs.Count(r => RunningTimer.IsRunning(r, now)) > 1)
        {
            throw Refused(SyncErrors.TimerRunning, "Another timer is running.");
        }
    }

    private Task<(List<EntityEntry> Rows, bool StoppedEarly)> Load(SyncTable table, Guid userId, CancellationToken cancel, long since = 0, List<Guid>? ids = null) =>
        (Task<(List<EntityEntry>, bool)>)LoadTable.MakeGenericMethod(table.RowType).Invoke(this, [userId, since, ids, cancel])!;

    /// <summary>
    /// The rows with these ids, or without ids one more than a page of the rows above a version.
    /// The second kind stops early at a row after <see cref="MaxPageText"/>.
    /// </summary>
    private async Task<(List<EntityEntry> Rows, bool StoppedEarly)> LoadRows<T>(Guid userId, long since, List<Guid>? ids, CancellationToken cancel)
        where T : class
    {
        var rows = database.Set<T>().IgnoreQueryFilters().Where(r => EF.Property<Guid>(r, ServerDbContext.UserId) == userId);
        rows = ids is null
            ? rows.Where(r => EF.Property<long?>(r, SyncColumns.ServerVersion) > since)
                .OrderBy(r => EF.Property<long?>(r, SyncColumns.ServerVersion))
                .Take(PullReply.MaxRows + 1)
            : rows.Where(r => ids.Contains(EF.Property<Guid>(r, "Id")));

        List<EntityEntry> loaded = [];
        var text = 0L;
        await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(cancel))
        {
            if (ids is null && text > MaxPageText)
            {
                return (loaded, true);
            }

            var entry = database.Entry(row);
            loaded.Add(entry);
            text += entry.Properties.Sum(p => (p.CurrentValue as string)?.Length ?? 0);
        }

        return (loaded, false);
    }

    private static T Get<T>(EntityEntry entry, string property) => (T)entry.Property(property).CurrentValue!;

    private static long Version(EntityEntry entry) => Get<long>(entry, SyncColumns.ServerVersion);

    private static SyncRow Read(EntityEntry entry) => SyncRow.From(
        entry.Entity,
        Get<Guid>(entry, "Id"),
        Get<bool>(entry, SyncColumns.IsDeleted),
        Get<Dictionary<string, DateTime>>(entry, SyncColumns.FieldClock),
        Get<Dictionary<string, Guid>>(entry, ServerDbContext.FieldDevices));

    private EntityEntry Write(EntityEntry? entry, SyncRow merged, Guid userId, long version)
    {
        if (merged.MissingFields().FirstOrDefault() is { } missing)
        {
            throw Refused(SyncErrors.InvalidValue, "A new row needs this field.", merged, missing);
        }

        var row = merged.ToRow();
        if (row is RoutineCheck check && check.Id != RoutineCheck.IdFor(check.RoutineItemId, check.Day))
        {
            throw Refused(SyncErrors.InvalidValue, "The id of a routine check must be made from its item and day.", merged);
        }

        if (row is TimerRun run && !RunningTimer.HasPhase(run.Setup, run.PhaseIndex))
        {
            throw Refused(SyncErrors.InvalidValue, "The timer's setup has no such phase.", merged, nameof(TimerRun.PhaseIndex));
        }

        if (entry is null)
        {
            entry = database.Entry(row);
            entry.Property(ServerDbContext.UserId).CurrentValue = userId;
            SetSyncColumns(entry);
            entry.State = EntityState.Added;
        }
        else
        {
            // A setup is replaced as a whole. SetValues would write into the object that the old value still uses.
            foreach (var setup in entry.ComplexProperties)
            {
                setup.CurrentValue = database.Entry(row).ComplexProperty(setup.Metadata.Name).CurrentValue;
            }

            entry.CurrentValues.SetValues(row);
            SetSyncColumns(entry);
        }

        return entry;

        void SetSyncColumns(EntityEntry target)
        {
            target.Property(SyncColumns.DeviceId).CurrentValue = merged.DeviceId;
            target.Property(SyncColumns.IsDeleted).CurrentValue = merged.IsDeleted;
            target.Property(SyncColumns.ServerVersion).CurrentValue = version;
            target.Property(SyncColumns.FieldClock).CurrentValue = merged.Fields.ToDictionary(f => f.Key, f => f.Value.ChangedAtUtc);
            target.Property(ServerDbContext.FieldDevices).CurrentValue = merged.Fields.ToDictionary(f => f.Key, f => f.Value.DeviceId);
        }
    }
}
