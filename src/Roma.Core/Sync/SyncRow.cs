using Roma.Core.Days;

namespace Roma.Core.Sync;

/// <summary>A field's value, when it was last changed and by which device.</summary>
public sealed record FieldChange
{
    public FieldChange(object? value, DateTime changedAtUtc, Guid deviceId)
    {
        // Postgres keeps whole microseconds, so the finer part is dropped everywhere to keep both sides the same.
        Value = value is DateTime time ? time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMicrosecond)) : value;
        ChangedAtUtc = changedAtUtc;
        DeviceId = deviceId;
    }

    public object? Value { get; }

    /// <summary>In full precision.</summary>
    public DateTime ChangedAtUtc { get; }

    public Guid DeviceId { get; }
}

/// <summary>
/// A row as it is synced: its fields, each with its last change. A field that has been empty (null or false)
/// since the row was made is missing.
/// </summary>
public sealed record SyncRow(SyncTable Table, Guid Id, IReadOnlyDictionary<string, FieldChange> Fields)
{
    public bool IsDeleted => Fields.ContainsKey(SyncTable.IsDeleted);

    /// <summary>
    /// The row's turn among rows that travel together: a section goes first (-1) and a deleted section last (1), with
    /// every other row between them (0). The app sends the rows that wait in this order, and the server gives the rows
    /// of a push their versions in it. So wherever a sync is cut off, a computer has no item without the new section it
    /// was put in, and no deleted section without the moves of its items that were saved with the deletion.
    /// Known limit: a row that changes again gets a later version. An item that was moved and has changed since can
    /// therefore still come after the deletion, on a computer that has been away since before it. README.md says what
    /// that computer shows, and what an app or a server from before this order does.
    /// </summary>
    public int Turn => Table.RowType != typeof(Section) ? 0 : IsDeleted ? 1 : -1;

    /// <summary>The device that made the last change to the row.</summary>
    public Guid DeviceId => Fields.Values.MaxBy(f => (f.ChangedAtUtc, f.DeviceId))!.DeviceId;

    /// <summary>Takes a stored row apart. The two maps hold the time and the device of each field's last change.</summary>
    public static SyncRow From(
        object row, Guid id, bool isDeleted, IReadOnlyDictionary<string, DateTime> times, IReadOnlyDictionary<string, Guid> devices)
    {
        var table = SyncTable.All[row.GetType().Name];
        return new SyncRow(table, id, times.ToDictionary(
            t => t.Key,
            t => new FieldChange(table.Fields[t.Key].Property is { } property ? property.GetValue(row) : isDeleted, t.Value, devices[t.Key])));
    }

    /// <summary>The names of the fields a complete row must have and this one does not.</summary>
    public IEnumerable<string> MissingFields() =>
        Table.Fields.Values.Where(f => f.IsRequired && !Fields.ContainsKey(f.Name)).Select(f => f.Name);

    /// <summary>Makes the row, such as a <see cref="Days.Section"/>. The row must be complete.</summary>
    public object ToRow()
    {
        if (MissingFields().Any())
        {
            throw new InvalidOperationException($"This {Table.Name} row is not complete.");
        }

        var row = Activator.CreateInstance(Table.RowType)!;
        Table.RowType.GetProperty("Id")!.SetValue(row, Id);
        Table.RowType.GetProperty("DeviceId")?.SetValue(row, DeviceId);
        foreach (var (name, field) in Fields)
        {
            Table.Fields[name].Property?.SetValue(row, field.Value);
        }

        return row;
    }
}
