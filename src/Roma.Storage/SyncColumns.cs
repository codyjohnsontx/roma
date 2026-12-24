namespace Roma.Storage;

/// <summary>
/// The columns every synced row has besides its id and its own fields. They are EF Core shadow
/// properties, so the row types in Roma.Core do not carry them. Read one with
/// <c>context.Entry(row).Property(SyncColumns.IsDeleted)</c>.
/// </summary>
public static class SyncColumns
{
    /// <summary>The device that last wrote the row (GUID).</summary>
    public const string DeviceId = "DeviceId";

    /// <summary>The deleted marker. Normal reads hide marked rows.</summary>
    public const string IsDeleted = "IsDeleted";

    /// <summary>Assigned by the server. Null until the row has been synced.</summary>
    public const string ServerVersion = "ServerVersion";

    /// <summary>
    /// A JSON map from field name to its last change time in UTC. A timer setup is one field.
    /// A change always gets a later time than the stored one, even when this computer's clock is behind it.
    /// A field that was still empty (null or false) when the row was made has no entry until it changes,
    /// so making the same routine check on two computers does not count as clearing what the other one set.
    /// </summary>
    public const string FieldClock = "FieldClock";
}
