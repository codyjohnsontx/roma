using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;

namespace Roma.Storage;

/// <summary>
/// The checklist as the local database holds it. The rules stay in <see cref="Checklist"/>:
/// change it there, then call <see cref="Save"/>, which writes the fields changed here since the last load or save.
/// Which sections are collapsed is kept here too, because that is local to this computer.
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

    /// <summary>Reads the checklist again, as a new store. This one is left as it is.</summary>
    /// <exception cref="RomaDatabaseException">The stored rows cannot be read.</exception>
    public ChecklistStore Reload() => Load(_database);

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
                context.OneOffItems.AsNoTracking().ToList());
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
    public void Save()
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

        context.SaveChanges();
        _saved = rows;
    }

    /// <summary>True while the checklist holds a change that is not saved, which it does after a failed <see cref="Save()"/>.</summary>
    public bool HasUnsavedChanges
    {
        get
        {
            var rows = Rows(Checklist);
            return rows.Count != _saved.Count || rows.Any(r => !r.Value.Equals(_saved.GetValueOrDefault(r.Key)));
        }
    }

    public bool IsCollapsed(Guid sectionId) => _collapsed.Contains(sectionId);

    /// <summary>Saves whether this computer shows the section collapsed.</summary>
    public void SetCollapsed(Guid sectionId, bool collapsed)
    {
        if (collapsed == IsCollapsed(sectionId))
        {
            return;
        }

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
