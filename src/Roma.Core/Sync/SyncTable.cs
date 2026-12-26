using System.Reflection;
using Roma.Core.Days;
using Roma.Core.Timers;

namespace Roma.Core.Sync;

/// <summary>
/// A synced table and its fields, read from the row type, so a property added there is synced too.
/// The id is not a field, and neither is a row's own device id: that is the device of its last change.
/// </summary>
public sealed class SyncTable
{
    /// <summary>The deleted marker, a field like the others that is only ever set to true.</summary>
    public const string IsDeleted = "IsDeleted";

    private SyncTable(Type rowType, bool oneWriter = false, bool insertOnly = false)
    {
        RowType = rowType;
        OneWriter = oneWriter;
        InsertOnly = insertOnly;
        var fields = rowType.GetProperties().Where(p => p.CanWrite && p.Name is not ("Id" or "DeviceId")).Select(p => new SyncField(p));
        Fields = (insertOnly ? fields : fields.Append(new SyncField(IsDeleted, typeof(bool)))).ToDictionary(f => f.Name);
    }

    public static IReadOnlyDictionary<string, SyncTable> All { get; } = new[]
    {
        new SyncTable(typeof(Section)),
        new SyncTable(typeof(RoutineItem)),
        new SyncTable(typeof(RoutineCheck)),
        new SyncTable(typeof(OneOffItem)),
        new SyncTable(typeof(TimerRun), oneWriter: true),
        new SyncTable(typeof(TimeEntry), oneWriter: true, insertOnly: true),
    }.ToDictionary(t => t.Name);

    public string Name => RowType.Name;
    public Type RowType { get; }

    /// <summary>Only the device that made a row writes it.</summary>
    public bool OneWriter { get; }

    /// <summary>Rows are only ever added. A row that is already there stays as it is, and none is deleted.</summary>
    public bool InsertOnly { get; }

    public IReadOnlyDictionary<string, SyncField> Fields { get; }
}

/// <summary>One field of a synced table. A timer setup is one field.</summary>
public sealed class SyncField
{
    internal SyncField(string name, Type type) => (Name, Type) = (name, type);

    internal SyncField(PropertyInfo property)
        : this(property.Name, property.PropertyType)
    {
        Property = property;
        IsNullable = Nullable.GetUnderlyingType(Type) is not null
            || new NullabilityInfoContext().Create(property).WriteState == NullabilityState.Nullable;
    }

    public string Name { get; }
    public Type Type { get; }
    public bool IsNullable { get; }

    /// <summary>
    /// A row cannot do without this field. The others can be missing from a row, which means null or false:
    /// a field that has been empty since the row was made has no change to send.
    /// </summary>
    public bool IsRequired => !IsNullable && Type != typeof(bool);

    /// <summary>Null for the deleted marker, which the row types do not have.</summary>
    internal PropertyInfo? Property { get; }
}
