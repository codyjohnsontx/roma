using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;

namespace Roma.Storage;

/// <summary>
/// A checklist loaded from the database. The day rules stay in <see cref="Core.Days.Checklist"/>;
/// this only writes the rows that changed since the last load or save.
/// Load a new one after something else has written these tables.
/// </summary>
public sealed class ChecklistStore
{
    private readonly RomaDatabase _database;
    private Dictionary<Guid, object> _saved;

    internal ChecklistStore(RomaDatabase database, TimeProvider time)
    {
        _database = database;
        using var context = database.CreateContext();
        Checklist = new Checklist(
            time,
            context.Sections.AsNoTracking(),
            context.RoutineItems.AsNoTracking(),
            context.RoutineChecks.AsNoTracking(),
            context.OneOffItems.AsNoTracking());
        _saved = Rows();
    }

    public Checklist Checklist { get; }

    /// <summary>
    /// Writes every change in one transaction. The time of the save is the change time in the
    /// per-field clock, so save after each change.
    /// </summary>
    public void Save()
    {
        var rows = Rows();
        using var context = _database.CreateContext();
        foreach (var (id, row) in rows)
        {
            if (!row.Equals(_saved.GetValueOrDefault(id)))
            {
                context.Put(row);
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

    private Dictionary<Guid, object> Rows()
    {
        var rows = new Dictionary<Guid, object>();
        foreach (var row in Checklist.Sections) rows.Add(row.Id, row);
        foreach (var row in Checklist.RoutineItems) rows.Add(row.Id, row);
        foreach (var row in Checklist.RoutineChecks) rows.Add(row.Id, row);
        foreach (var row in Checklist.OneOffItems) rows.Add(row.Id, row);
        return rows;
    }
}
