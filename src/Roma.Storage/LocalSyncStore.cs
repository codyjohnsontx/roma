using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Roma.Data;

namespace Roma.Storage;

/// <summary>Rows to send in one push, as they were when they were read.</summary>
public sealed record PushBatch(PushRequest Request, IReadOnlyList<SyncRow> Rows);

/// <summary>The list does not belong to the account that a <see cref="LocalSyncStore"/> was asked to use it for. Nothing was changed.</summary>
public sealed class OtherAccountException() : Exception("The list belongs to another account.");

/// <summary>What became of a pulled page.</summary>
public enum PullResult
{
    /// <summary>It was not stored, because the list has been synced further or given to another account since it was asked for.</summary>
    Outdated,

    /// <summary>It was stored and brought nothing that the list did not have.</summary>
    NothingNew,

    /// <summary>It was stored and changed the list.</summary>
    Changed,
}

/// <summary>
/// The local database as sync uses it: the rows that wait to be sent, and the rows the server sends.
/// Every method is one transaction that no other open copy of Roma can write into, and none of them waits for the network.
/// A method that names an account changes nothing when the list belongs to another one, so an answer that arrives late
/// can never mix two people's lists. Unless it returns that, it throws <see cref="OtherAccountException"/>.
/// Only <see cref="HandOver"/> gives a list that has an account to another one.
/// </summary>
public sealed class LocalSyncStore(RomaDatabase database)
{
    private static readonly MethodInfo LoadTable = Generic(nameof(LoadRows));
    private static readonly MethodInfo MarkTable = Generic(nameof(MarkRows));
    private static readonly MethodInfo AnyRefusedInTable = Generic(nameof(AnyRefusedRows));

    /// <summary>The account the list belongs to, or null while it belongs to nobody.</summary>
    public SyncAccount? GetAccount() => Use(context => Account(context) is { } a ? new SyncAccount(a.AccountId, a.Email, a.Since, a.LastSyncedAtUtc) : null);

    /// <summary>
    /// Gives a list that belongs to nobody to this account. Returns false, and changes nothing, when it belongs to another one.
    /// </summary>
    public bool Claim(string accountId, string? email) => Use(context =>
    {
        var account = Account(context);
        if (account is null)
        {
            context.Add(new SyncAccountRow { AccountId = accountId, Email = email });
        }
        else if (account.AccountId != accountId)
        {
            return false;
        }
        else
        {
            account.Email = email ?? account.Email;
        }

        context.SaveSynced();
        return true;
    });

    /// <summary>
    /// Gives the list to this account, whoever had it before, and syncs it from the beginning as <see cref="StartOver(string)"/> does.
    /// The unfinished timers of the first account's other computers are dropped here, because the new account never hears of them.
    /// This is only for the person's own answer.
    /// </summary>
    public void HandOver(string accountId, string? email) => Use(context =>
    {
        var account = Account(context);
        if (account is null)
        {
            context.Add(account = new SyncAccountRow { AccountId = accountId });
        }
        else if (account.AccountId != accountId)
        {
            account.LastSyncedAtUtc = null;
            var deviceId = database.DeviceId;
            context.TimerRuns
                .Where(r => r.DeviceId != deviceId && (r.State == TimerRunState.Running || r.State == TimerRunState.Paused))
                .ExecuteDelete();
        }

        account.AccountId = accountId;
        account.Email = email;
        StartOver(context, account);
        return true;
    });

    /// <summary>
    /// Syncs the account's list from the beginning: everything is pulled again and every row is sent,
    /// except the timers and logged time of other devices.
    /// </summary>
    public void StartOver(string accountId) => UseOwn(accountId, (context, account) =>
    {
        StartOver(context, account);
        return true;
    });

    public bool HasRefused(string accountId) => UseOwn(accountId, (context, _) =>
        SyncTable.All.Values.Any(table => (bool)AnyRefusedInTable.MakeGenericMethod(table.RowType).Invoke(this, [context, table])!));

    /// <summary>Puts the rows that the server refused back in the queue.</summary>
    public void RetryRefused(string accountId) => UseOwn(accountId, (context, _) =>
    {
        Mark(context, SendState.Refused, SendState.Waiting);
        return true;
    });

    /// <summary>
    /// The next rows to send, or null when none wait: sections first, then the other rows with the oldest change first,
    /// then deleted sections, as <see cref="SyncRow.Turn"/> says. A row is sent whole, so it does not matter what the
    /// server already has of it.
    /// </summary>
    public PushBatch? NextPush(string accountId, int maxRows = PushRequest.MaxRows, int maxBytes = PushRequest.MaxBytes) => UseOwn(accountId, (context, _) =>
    {
        var waiting = SyncTable.All.Values
            .SelectMany(table => Load(context, table, ids: null))
            .Select(entry => (Row: Read(entry), IsRunning: entry.Entity is TimerRun { State: TimerRunState.Running }))
            // A deleted section waits for every other row, also for one that changed after it, so it goes in the last push.
            .OrderBy(r => r.Row.Turn)
            // Only one timer may run per account, so a stopped one has to arrive before the one started after it.
            .ThenBy(r => r.IsRunning)
            .ThenBy(r => r.Row.Fields.Values.Max(f => f.ChangedAtUtc))
            .Select(r => r.Row);
        List<SyncRow> rows = [];
        List<RowMessage> messages = [];
        // The request around the rows, with room to spare.
        var bytes = 200;
        foreach (var row in waiting)
        {
            var message = RowMessage.From(row);
            bytes += JsonSerializer.SerializeToUtf8Bytes(message, SyncJson.Options).Length + 1;
            // One row always goes, so that a row which is too large is refused by itself.
            if (rows.Count == maxRows || (rows.Count > 0 && bytes > maxBytes))
            {
                break;
            }

            rows.Add(row);
            messages.Add(message);
        }

        return rows.Count == 0 ? null : new PushBatch(new PushRequest(database.DeviceId, messages), rows);
    });

    /// <summary>Takes rows out of the queue, except those that have changed again since they were read.</summary>
    public void MarkSent(string accountId, IEnumerable<SyncRow> rows) => Mark(accountId, rows, SendState.Sent);

    /// <summary>Sets a row aside that the server refused. It keeps its changes and is sent again once it changes.</summary>
    public void MarkRefused(string accountId, SyncRow row) => Mark(accountId, [row], SendState.Refused);

    /// <summary>
    /// Gives the waiting changes of this device that are stamped later than now the current time, and pulls everything again:
    /// a change from elsewhere that lost to the wrong time here may be the later one now, and the server does not send it twice.
    /// In the same save, the items that the wrong clock dated after today move to today, as <see cref="MoveToToday"/> says.
    /// Returns false when there are none, and then a clock that is ahead has not been corrected yet.
    /// </summary>
    public bool RestampFromFuture(string accountId) => UseOwn(accountId, (context, account) =>
    {
        var now = database.Time.GetUtcNow().UtcDateTime;
        var waiting = SyncTable.All.Values.SelectMany(table => Load(context, table, ids: null)).ToList();
        // First, while the change times still tell which clock dated an item.
        MoveToToday(context, waiting, now);
        var isAny = false;
        foreach (var entry in waiting)
        {
            var devices = Get<Dictionary<string, Guid>>(entry, LocalColumns.FieldDevices);
            var clock = Get<Dictionary<string, DateTime>>(entry, SyncColumns.FieldClock);
            if (clock.Any(IsAhead))
            {
                entry.Property(SyncColumns.FieldClock).CurrentValue = clock.ToDictionary(f => f.Key, f => IsAhead(f) ? now : f.Value);
                isAny = true;
            }

            bool IsAhead(KeyValuePair<string, DateTime> field) => field.Value > now && devices[field.Key] == database.DeviceId;
        }

        if (isAny)
        {
            account.Since = 0;
        }

        context.SaveSynced();
        return isAny;
    });

    /// <summary>
    /// Merges a page of the server's rows into the list with <see cref="SyncMerge"/> and moves on to its version, all or nothing.
    /// A local change that still waits stays in the queue.
    /// </summary>
    /// <param name="accountId">The account the page is from.</param>
    /// <param name="since">The version the page was asked for with.</param>
    /// <param name="page">The server's reply.</param>
    /// <exception cref="SyncException">The page has something that this version of Roma does not know. Nothing was stored.</exception>
    public PullResult ApplyPull(string accountId, long since, PullReply page)
    {
        var pulled = page.Rows.Select(r => (Row: r.ToSyncRow(), Version: r.ServerVersion)).ToList();
        return Use(context =>
        {
            if (Account(context) is not { } account || account.AccountId != accountId || account.Since != since)
            {
                return PullResult.Outdated;
            }

            var isChanged = false;
            foreach (var table in pulled.GroupBy(p => p.Row.Table))
            {
                var stored = Load(context, table.Key, [.. table.Select(p => p.Row.Id)]).ToDictionary(e => Get<Guid>(e, "Id"));
                foreach (var (row, version) in table)
                {
                    var entry = stored.GetValueOrDefault(row.Id);
                    var before = entry is null ? null : Read(entry);
                    var merged = SyncMerge.Merge(before, row);
                    if (entry is null || !ReferenceEquals(merged, before))
                    {
                        stored[row.Id] = entry = Write(context, entry, merged);
                        isChanged = true;
                    }

                    entry.Property(SyncColumns.ServerVersion).CurrentValue = version;
                }
            }

            account.Since = page.ServerVersion;
            context.SaveSynced();
            return isChanged ? PullResult.Changed : PullResult.NothingNew;
        });
    }

    /// <summary>Remembers that a sync has just finished.</summary>
    public void SetSynced(string accountId) => UseOwn(accountId, (context, account) =>
    {
        account.LastSyncedAtUtc = database.Time.GetUtcNow().UtcDateTime;
        context.SaveSynced();
        return true;
    });

    private static MethodInfo Generic(string name) => typeof(LocalSyncStore).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private T Use<T>(Func<RomaDbContext, T> use)
    {
        // The screen saves on its own thread, and neither may change a row that the other has just read.
        lock (database.OneWriter)
        {
            using var context = database.CreateContext();
            // It takes the write lock at once, so another open copy of Roma cannot change what is read here before it is written.
            using var transaction = context.Database.BeginTransaction();
            var result = use(context);
            transaction.Commit();
            return result;
        }
    }

    /// <exception cref="OtherAccountException">The list does not belong to this account.</exception>
    private T UseOwn<T>(string accountId, Func<RomaDbContext, SyncAccountRow, T> use) => Use(context =>
        Account(context) is { } account && account.AccountId == accountId ? use(context, account) : throw new OtherAccountException());

    private static SyncAccountRow? Account(RomaDbContext context) => context.Set<SyncAccountRow>().SingleOrDefault();

    private void Mark(string accountId, IEnumerable<SyncRow> rows, SendState state) => UseOwn(accountId, (context, _) =>
    {
        foreach (var table in rows.GroupBy(r => r.Table))
        {
            var sent = table.ToDictionary(r => r.Id);
            foreach (var entry in Load(context, table.Key, [.. sent.Keys]))
            {
                // Every change moves a field's clock forward, so the same clock means the same row.
                var clock = Get<Dictionary<string, DateTime>>(entry, SyncColumns.FieldClock);
                var fields = sent[Get<Guid>(entry, "Id")].Fields;
                if (clock.Count == fields.Count && clock.All(f => fields.TryGetValue(f.Key, out var field) && field.ChangedAtUtc == f.Value))
                {
                    entry.Property(LocalColumns.SendState).CurrentValue = state;
                }
            }
        }

        context.SaveSynced();
        return true;
    });

    private void StartOver(RomaDbContext context, SyncAccountRow account)
    {
        account.Since = 0;
        context.SaveSynced();
        Mark(context, from: null, SendState.Waiting);
    }

    private void Mark(RomaDbContext context, SendState? from, SendState to)
    {
        foreach (var table in SyncTable.All.Values)
        {
            MarkTable.MakeGenericMethod(table.RowType).Invoke(this, [context, table, from, to]);
        }
    }

    private void MarkRows<T>(RomaDbContext context, SyncTable table, SendState? from, SendState to)
        where T : class =>
        Own<T>(context, table)
            .Where(r => from == null || EF.Property<SendState>(r, LocalColumns.SendState) == from)
            .ExecuteUpdate(set => set.SetProperty(r => EF.Property<SendState>(r, LocalColumns.SendState), to));

    private bool AnyRefusedRows<T>(RomaDbContext context, SyncTable table)
        where T : class =>
        Own<T>(context, table).Any(r => EF.Property<SendState>(r, LocalColumns.SendState) == SendState.Refused);

    private List<EntityEntry> Load(RomaDbContext context, SyncTable table, List<Guid>? ids) =>
        (List<EntityEntry>)LoadTable.MakeGenericMethod(table.RowType).Invoke(this, [context, table, ids])!;

    /// <summary>The rows with these ids, or without ids the ones that wait to be sent.</summary>
    private List<EntityEntry> LoadRows<T>(RomaDbContext context, SyncTable table, List<Guid>? ids)
        where T : class
    {
        var rows = ids is null
            ? Own<T>(context, table).Where(r => EF.Property<SendState>(r, LocalColumns.SendState) == SendState.Waiting)
            : context.Set<T>().IgnoreQueryFilters().Where(r => ids.Contains(EF.Property<Guid>(r, "Id")));
        return [.. rows.AsEnumerable().Select(r => (EntityEntry)context.Entry(r))];
    }

    /// <summary>The rows this device may send, deleted ones included: all but the timers and logged time of other devices.</summary>
    private IQueryable<T> Own<T>(RomaDbContext context, SyncTable table)
        where T : class
    {
        var rows = context.Set<T>().IgnoreQueryFilters();
        var deviceId = database.DeviceId;
        return table.OneWriter ? rows.Where(r => EF.Property<Guid>(r, SyncColumns.DeviceId) == deviceId) : rows;
    }

    /// <summary>
    /// Moves the items that this device made while its clock was ahead, and that are dated after today for that reason,
    /// to today: the day the clock shows now. It never moves one further back, because how far the clock was ahead is not stored.
    /// A moved item takes along what it carries for the days after today: its check, its logged time, and that it
    /// was taken off a day or stopped. So nothing is checked on a day that has not come. Its unfinished timer counts as
    /// started now, so the time and the check that are still to come from it go to today too. A timer that was stopped or
    /// finished after the clock was corrected, but before this ran, gave its time and its check the wrong day at the right
    /// time. They move as well, so what a moved item takes along is told by its day alone and not by its change time.
    /// Apart from a check by such a timer, an every-day item is checked today, or off today's list, only when it was so on
    /// the last day that the wrong clock is known to have shown: the day of the latest change time that is ahead. A later
    /// day on which nothing at all was changed left no change time, so it cannot be seen here, and then the check of the
    /// day before it is taken for today's.
    /// Checks, logged time and timers of older items keep the day the wrong clock gave them.
    /// </summary>
    private void MoveToToday(RomaDbContext context, List<EntityEntry> waiting, DateTime now)
    {
        var days = new DayClock(database.Time);
        var today = days.DayAt(now);
        // Read before anything moves, because a moved field gets the time it is now.
        var lastShown = days.DayAt(waiting.SelectMany(ChangeTimesHere).Append(now).Max());
        HashSet<Guid> moved = [];
        foreach (var entry in waiting)
        {
            switch (entry.Entity)
            {
                case OneOffItem item when IsDatedAhead(entry, nameof(OneOffItem.Day)):
                    moved.Add(item.Id);
                    Set(entry, nameof(OneOffItem.Day), today);
                    if (item.DoneOn > today)
                    {
                        Set(entry, nameof(OneOffItem.DoneOn), today);
                    }

                    break;
                case RoutineItem item when IsDatedAhead(entry, nameof(RoutineItem.StartsOn)):
                    moved.Add(item.Id);
                    Set(entry, nameof(RoutineItem.StartsOn), today);
                    // Stopped on a day after today. It was last on the list the day before, so it stays stopped.
                    if (item.EndsOn >= today)
                    {
                        Set(entry, nameof(RoutineItem.EndsOn), today.AddDays(-1));
                    }

                    break;
            }
        }

        foreach (var entry in waiting.Where(e => e.Entity is TimeEntry time && moved.Contains(time.ItemId) && time.Day > today))
        {
            Set(entry, nameof(TimeEntry.Day), today);
        }

        foreach (var entry in waiting.Where(e => e.Entity is TimerRun { State: TimerRunState.Running or TimerRunState.Paused } run
            && moved.Contains(run.ItemId) && days.DayAt(run.StartedAtUtc) > today))
        {
            Set(entry, nameof(TimerRun.StartedAtUtc), now);
        }

        var checks = waiting
            .Where(e => e.Entity is RoutineCheck check && moved.Contains(check.RoutineItemId) && check.Day > today
                && Get<Dictionary<string, Guid>>(e, LocalColumns.FieldDevices)[nameof(RoutineCheck.Day)] == database.DeviceId)
            .GroupBy(e => ((RoutineCheck)e.Entity).RoutineItemId)
            .ToList();
        foreach (var ofItem in checks)
        {
            // A check's id is made from its day, so it cannot change days. Today's check takes what the one of the last
            // shown day says, or one that a timer made after the clock was corrected. All of them are emptied and not
            // deleted: a deleted row stays deleted, and then nobody could check the item on that day.
            var ofDays = ofItem.Select(e => (RoutineCheck)e.Entity).ToList();
            var isDone = ofDays.Any(c => c.IsDone && (c.Day == lastShown || c.DoneAtUtc <= now));
            var isRemoved = ofDays.Any(c => c.IsRemoved && c.Day == lastShown);
            foreach (var entry in ofItem)
            {
                Set(entry, nameof(RoutineCheck.IsDone), false);
                Set(entry, nameof(RoutineCheck.DoneAtUtc), null);
                Set(entry, nameof(RoutineCheck.IsRemoved), false);
            }

            if (isDone || isRemoved)
            {
                PutCheck(context, ofItem.Key, today, isDone, isRemoved, now);
            }
        }

        IEnumerable<DateTime> ChangeTimesHere(EntityEntry entry)
        {
            var devices = Get<Dictionary<string, Guid>>(entry, LocalColumns.FieldDevices);
            return Get<Dictionary<string, DateTime>>(entry, SyncColumns.FieldClock).Where(f => devices[f.Key] == database.DeviceId).Select(f => f.Value);
        }

        // The day was the clock's own today when the row was made, and it was made here: its change time is ahead, by
        // more than the server lets through, so the server has refused every push with the row and has nothing of it.
        // A row dated later on purpose has a change time that is not ahead, or a day after the one its change time falls on.
        bool IsDatedAhead(EntityEntry entry, string field) =>
            Get<Dictionary<string, Guid>>(entry, LocalColumns.FieldDevices)[field] == database.DeviceId
            && Get<Dictionary<string, DateTime>>(entry, SyncColumns.FieldClock)[field] is var changedAt
            && changedAt > now + PushRequest.MaxClockLead
            && Get<DateOnly>(entry, field) is var day
            && day > today
            && day <= days.DayAt(changedAt);

        void Set(EntityEntry entry, string field, object? value) => Change(entry, field, value, now);
    }

    /// <summary>Checks a routine item on a day, or takes it off that day, as a change made here now.</summary>
    private void PutCheck(RomaDbContext context, Guid routineItemId, DateOnly day, bool isDone, bool isRemoved, DateTime now)
    {
        var table = SyncTable.All[nameof(RoutineCheck)];
        var id = RoutineCheck.IdFor(routineItemId, day);
        var entry = Load(context, table, [id]).SingleOrDefault();
        if (entry is null)
        {
            var check = new RoutineCheck { Id = id, RoutineItemId = routineItemId, Day = day };
            string[] fields = [nameof(RoutineCheck.RoutineItemId), nameof(RoutineCheck.Day)];
            var device = database.DeviceId;
            entry = Write(context, null, SyncRow.From(check, id, isDeleted: false, fields.ToDictionary(f => f, _ => now), fields.ToDictionary(f => f, _ => device)));
        }

        if (isDone)
        {
            Change(entry, nameof(RoutineCheck.IsDone), true, now);
            Change(entry, nameof(RoutineCheck.DoneAtUtc), now, now);
        }

        if (isRemoved)
        {
            Change(entry, nameof(RoutineCheck.IsRemoved), true, now);
        }

        entry.Property(LocalColumns.SendState).CurrentValue = SendState.Waiting;
    }

    /// <summary>Gives a field another value as a change that this device makes now. Does nothing when it has the value already.</summary>
    private void Change(EntityEntry entry, string field, object? value, DateTime now)
    {
        if (Equals(entry.Property(field).CurrentValue, value))
        {
            return;
        }

        entry.Property(field).CurrentValue = value;
        entry.Property(SyncColumns.FieldClock).CurrentValue =
            new Dictionary<string, DateTime>(Get<Dictionary<string, DateTime>>(entry, SyncColumns.FieldClock)) { [field] = now };
        entry.Property(LocalColumns.FieldDevices).CurrentValue =
            new Dictionary<string, Guid>(Get<Dictionary<string, Guid>>(entry, LocalColumns.FieldDevices)) { [field] = database.DeviceId };
    }

    private static T Get<T>(EntityEntry entry, string property) => (T)entry.Property(property).CurrentValue!;

    private static SyncRow Read(EntityEntry entry) => SyncRow.From(
        entry.Entity,
        Get<Guid>(entry, "Id"),
        Get<bool>(entry, SyncColumns.IsDeleted),
        Get<Dictionary<string, DateTime>>(entry, SyncColumns.FieldClock),
        Get<Dictionary<string, Guid>>(entry, LocalColumns.FieldDevices));

    private static EntityEntry Write(RomaDbContext context, EntityEntry? entry, SyncRow merged)
    {
        if (merged.MissingFields().FirstOrDefault() is { } missing)
        {
            throw new SyncException(new(SyncErrors.InvalidValue, "A new row needs this field.", merged.Table.Name, merged.Id, missing));
        }

        var row = merged.ToRow();
        var isNew = entry is null;
        if (entry is null)
        {
            entry = context.Entry(row);
        }
        else
        {
            // A setup is replaced as a whole. SetValues would write into the object that the old value still uses.
            foreach (var setup in entry.ComplexProperties)
            {
                setup.CurrentValue = context.Entry(row).ComplexProperty(setup.Metadata.Name).CurrentValue;
            }

            entry.CurrentValues.SetValues(row);
        }

        entry.Property(SyncColumns.DeviceId).CurrentValue = merged.DeviceId;
        entry.Property(SyncColumns.IsDeleted).CurrentValue = merged.IsDeleted;
        entry.Property(SyncColumns.FieldClock).CurrentValue = merged.Fields.ToDictionary(f => f.Key, f => f.Value.ChangedAtUtc);
        entry.Property(LocalColumns.FieldDevices).CurrentValue = merged.Fields.ToDictionary(f => f.Key, f => f.Value.DeviceId);
        if (isNew)
        {
            entry.Property(LocalColumns.SendState).CurrentValue = SendState.Sent;
            entry.State = EntityState.Added;
        }

        return entry;
    }
}
