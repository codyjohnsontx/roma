namespace Roma.Storage;

/// <summary>This computer's device id, in a one-row table that is never synced.</summary>
internal sealed class LocalDevice
{
    public const int OnlyKey = 1;

    public int Key { get; init; } = OnlyKey;
    public required Guid DeviceId { get; init; }
}
