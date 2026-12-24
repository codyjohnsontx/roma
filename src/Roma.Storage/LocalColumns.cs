namespace Roma.Storage;

/// <summary>What only this computer keeps about a synced row, in EF Core shadow properties like <see cref="Data.SyncColumns"/>.</summary>
internal static class LocalColumns
{
    /// <summary>
    /// A JSON map from field name to the device that last changed it, next to the times in the field clock.
    /// The server needs both, and a pulled field keeps the device it came with.
    /// </summary>
    public const string FieldDevices = "FieldDevices";

    /// <summary>
    /// Whether the row waits to be sent (<see cref="Storage.SendState"/>). It is written with the change itself,
    /// so there is never a change that sync does not know about.
    /// </summary>
    public const string SendState = "SendState";
}

/// <summary>Where a synced row stands with the server.</summary>
internal enum SendState
{
    /// <summary>The server has everything in the row.</summary>
    Sent,

    /// <summary>The row has a change that the server has not confirmed.</summary>
    Waiting,

    /// <summary>The server refused the row as it is now. It is kept and not sent again until it changes or the person asks.</summary>
    Refused,
}
