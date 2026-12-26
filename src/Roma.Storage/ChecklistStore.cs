using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
using Roma.Core.Timers;
using Roma.Data;

namespace Roma.Storage;

/// <summary>The unfinished timers of other computers, with the account the list belonged to when they were read, or null when it had none.</summary>
public sealed record OtherTimers(string? AccountId, IReadOnlyList<TimerRun> Runs);

/// <summary>
/// The checklist as the local database holds it. The rules stay in <see cref="Checklist"/>:
/// change it there, then call <see cref="Save()"/>, which writes the fields changed here since the last load or save.
/// A <see cref="TimerEngine"/> over this checklist is saved with <see cref="Save(TimerUpdate)"/>.
/// Which sections are collapsed is kept here too, because that is local to this computer.
/// Time entries are read for the history. The timer engine adds new ones to the checklist as it logs them,
/// and <see cref="Save(TimerUpdate)"/> writes them.
/// </summary>
public sealed class ChecklistStore
{
    private readonly RomaDatabase _database;
    private readonly HashSet<Guid> _collapsed;
    private Dictionary<Guid, object> _saved;

    private ChecklistStore(RomaDatabase database, Checklist checklist, IEnumerable<Guid> collapsed)
    {
        _database = database;
        Checklist = checklist;
        _collapsed = [.. collapsed];
        _saved = Rows(checklist);
    }

    public Checklist Checklist { get; }

    /// <summary>This computer's device id, which a <see cref="TimerEngine"/> needs.</summary>
    public Guid DeviceId => _database.DeviceId;

    /// <summary>Reads the checklist again, as a new store. This one is left as it is.</summary>
    /// <exception cref="RomaDatabaseException">The stored rows cannot be read.</exception>
    public ChecklistStore Reload() => Load(_database);

    /// <summary>
    /// The timer this computer was running or had paused when it was last saved, or null.
    /// Give it to a <see cref="TimerEngine"/> to go on with it after a restart.
    /// </summary>
    /// <exception cref="RomaDatabaseException">The stored timer cannot be read.</exception>
    public TimerRun? LoadTimer()
    {
        try
        {
            using var context = _database.CreateContext();
            var deviceId = DeviceId;
            return context.TimerRuns.AsNoTracking()
                .Where(r => r.DeviceId == deviceId && (r.State == TimerRunState.Running || r.State == TimerRunState.Paused))
                .OrderByDescending(r => r.StartedAtUtc)
                .FirstOrDefault();
        }
        catch (Exception e) when (e is not RomaDatabaseException)
        {
            throw new RomaDatabaseException(_database.FilePath, e.Message, e);
        }
    }

    /// <summary>
    /// The timers that other computers were running or had paused when they were last synced. They are only for
    /// showing with <see cref="TimerReading"/>: this computer never runs or saves another one's timer.
    /// </summary>
    /// <exception cref="RomaDatabaseException">The stored timers cannot be read.</exception>
    public OtherTimers LoadOtherTimers()
    {
        try
        {
            using var context = _database.CreateContext();
            var deviceId = DeviceId;
            var accountId = context.Set<SyncAccountRow>().Select(a => a.AccountId).SingleOrDefault();
            var runs = context.TimerRuns.AsNoTracking()
                .Where(r => r.DeviceId != deviceId && (r.State == TimerRunState.Running || r.State == TimerRunState.Paused))
                .ToList();
            return new OtherTimers(accountId, runs);
        }
        catch (Exception e) when (e is not RomaDatabaseException)
        {
            throw new RomaDatabaseException(_database.FilePath, e.Message, e);
        }
    }

    /// <exception cref="RomaDatabaseException">The stored rows cannot be read.</exception>
    public static ChecklistStore Load(RomaDatabase database)
    {
        try
        {
            using var context = database.CreateContext();
            var checklist = new Checklist(
                database.Time,
                context.Sections.AsNoTracking().ToList(),
                context.RoutineItems.AsNoTracking().ToList(),
                context.RoutineChecks.AsNoTracking().ToList(),
                context.OneOffItems.AsNoTracking().ToList(),
                context.TimeEntries.AsNoTracking().ToList(),
                context.Sections.IgnoreQueryFilters().Where(s => EF.Property<bool>(s, SyncColumns.IsDeleted)).Select(s => s.Id).ToList());
            return new ChecklistStore(database, checklist, context.Set<CollapsedSection>().AsNoTracking().Select(c => c.SectionId).ToList());
        }
        catch (Exception e) when (e is not RomaDatabaseException)
        {
            throw new RomaDatabaseException(database.FilePath, e.Message, e);
        }
    }

    /// <summary>
    /// Writes every row added, changed or removed since the last load or save, in one transaction.
    /// Only the changed fields of a row are written, so a second copy of the app keeps its changes to the others.
    /// If it fails nothing is written, and the next save tries the same rows again.
    /// </summary>
    public void Save() => Save(timerRows: []);

    /// <summary>
    /// Saves what one call to a <see cref="TimerEngine"/> over this checklist did: the timer and its logged time,
    /// together with every change to the checklist since the last load or save, in one transaction.
    /// If it throws, nothing was written and the engine and the checklist are ahead of the database:
    /// <see cref="Reload"/>, <see cref="LoadTimer"/> and make a new engine before changing anything else.
    /// </summary>
    public void Save(TimerUpdate update) =>
        // The engine's changes to items and checks are in the checklist, so they are written as its changed fields.
        Save(update.Rows.Where(row => row is TimerRun or TimeEntry));

    /// <summary>True while the checklist holds a change that is not saved, which it does after a failed <see cref="Save()"/>.</summary>
    public bool HasUnsavedChanges
    {
        get
        {
            var rows = Rows(Checklist);
            return rows.Count != _saved.Count || rows.Any(r => !r.Value.Equals(_saved.GetValueOrDefault(r.Key)));
        }
    }

    /// <summary>For syncing the same database.</summary>
    public LocalSyncStore Sync => new(_database);

    private void Save(IEnumerable<object> timerRows)
    {
        lock (_database.OneWriter)
        {
            SaveRows(timerRows);
        }
    }

    private void SaveRows(IEnumerable<object> timerRows)
    {
        var rows = Rows(Checklist);
        using var context = _database.CreateContext();
        foreach (var (id, row) in rows)
        {
            var baseline = _saved.GetValueOrDefault(id) ?? Untouched(row);
            if (!row.Equals(baseline))
            {
                context.Put(row, baseline);
            }
        }

        foreach (var (id, row) in _saved)
        {
            if (!rows.ContainsKey(id))
            {
                context.Delete(row);
            }
        }

        foreach (var row in timerRows)
        {
            context.Put(row);
        }

        context.SaveChanges();
        _saved = rows;
    }

    public bool IsCollapsed(Guid sectionId) => _collapsed.Contains(sectionId);

    /// <summary>Saves whether this computer shows the section collapsed.</summary>
    public void SetCollapsed(Guid sectionId, bool collapsed)
    {
        if (collapsed == IsCollapsed(sectionId))
        {
            return;
        }

        using var held = _database.OneWriter.EnterScope();
        using var context = _database.CreateContext();
        // One statement that is safe to repeat, so a second copy of the app changing the same section does no harm.
        if (collapsed)
        {
            context.Database.ExecuteSql($"INSERT OR IGNORE INTO CollapsedSection (SectionId) VALUES ({sectionId})");
        }
        else
        {
            context.Database.ExecuteSql($"DELETE FROM CollapsedSection WHERE SectionId = {sectionId}");
        }

        if (collapsed)
        {
            _collapsed.Add(sectionId);
        }
        else
        {
            _collapsed.Remove(sectionId);
        }
    }

    // Every copy of the app gives a check the same id, so one that is new here may already be stored.
    private static RoutineCheck? Untouched(object row) =>
        row is RoutineCheck check ? new RoutineCheck { Id = check.Id, RoutineItemId = check.RoutineItemId, Day = check.Day } : null;

    // The row types are records, so two copies of a row are equal exactly when no field differs.
    private static Dictionary<Guid, object> Rows(Checklist checklist) =>
        checklist.Sections.Select(r => KeyValuePair.Create(r.Id, (object)r))
            .Concat(checklist.RoutineItems.Select(r => KeyValuePair.Create(r.Id, (object)r)))
            .Concat(checklist.RoutineChecks.Select(r => KeyValuePair.Create(r.Id, (object)r)))
            .Concat(checklist.OneOffItems.Select(r => KeyValuePair.Create(r.Id, (object)r)))
            .ToDictionary();
}
