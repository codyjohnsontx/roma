using System.Text.Json;

namespace Roma.Core.Sync;

/// <summary>
/// The body of <c>POST /sync/push</c>: rows changed on one device. A push is stored whole or not at all, and sending
/// it again changes nothing. A row holds at least the fields that changed, and all of them if the server may not have it.
/// </summary>
/// <param name="DeviceId">The device that sends the push.</param>
/// <param name="Rows">At most <see cref="MaxRows"/>, in the order they were changed, with sections before them and deleted sections after them.</param>
public sealed record PushRequest(Guid DeviceId, IReadOnlyList<RowMessage> Rows)
{
    public const int MaxRows = 500;
    public const int MaxBytes = 1024 * 1024;

    /// <summary>How far a change time may be ahead of the server's clock.</summary>
    public static readonly TimeSpan MaxClockLead = TimeSpan.FromMinutes(5);
}

/// <summary>The reply to <c>GET /sync/pull?since=</c>, with rows in the order the server stored them.</summary>
/// <param name="Rows">The rows, deleted ones included.</param>
/// <param name="ServerVersion">What to send as <c>since</c> next time.</param>
/// <param name="HasMore">There are more rows now: pull again at once.</param>
public sealed record PullReply(IReadOnlyList<RowMessage> Rows, long ServerVersion, bool HasMore)
{
    public const int MaxRows = 500;
}

/// <summary>A row in a push or a pull. <paramref name="ServerVersion"/> is set only in a pull, and a push ignores it.</summary>
public sealed record RowMessage(string Table, Guid Id, IReadOnlyDictionary<string, FieldMessage> Fields, long? ServerVersion = null)
{
    public static RowMessage From(SyncRow row, long? serverVersion = null) => new(
        row.Table.Name,
        row.Id,
        row.Fields.ToDictionary(
            f => f.Key,
            f => new FieldMessage(JsonSerializer.SerializeToElement(f.Value.Value, SyncJson.Options), f.Value.ChangedAtUtc, f.Value.DeviceId)),
        serverVersion);

    /// <summary>Checks every name and value.</summary>
    /// <exception cref="SyncException">The row has a table, a field or a value that this version does not know.</exception>
    public SyncRow ToSyncRow()
    {
        if (!SyncTable.All.TryGetValue(Table, out var table))
        {
            throw new SyncException(new(SyncErrors.UnknownField, "There is no such table.", Table, Id));
        }

        return new SyncRow(table, Id, Fields.ToDictionary(f => f.Key, f => ToChange(table, f.Key, f.Value)));
    }

    private FieldChange ToChange(SyncTable table, string name, FieldMessage message)
    {
        if (!table.Fields.TryGetValue(name, out var field))
        {
            throw new SyncException(new(SyncErrors.UnknownField, "The table has no such field.", Table, Id, name));
        }

        try
        {
            var value = SyncJson.Read(message.Value, field);
            return message.ChangedAtUtc.Kind == DateTimeKind.Utc
                ? new FieldChange(value, message.ChangedAtUtc, message.DeviceId)
                : throw new JsonException("The change time must be in UTC and end in Z.");
        }
        catch (JsonException error)
        {
            throw new SyncException(new(SyncErrors.InvalidValue, error.Message, Table, Id, name), error);
        }
    }
}

/// <summary>One field in a push or a pull: its value and its last change.</summary>
public sealed record FieldMessage(JsonElement Value, DateTime ChangedAtUtc, Guid DeviceId);

/// <summary>The body of a refused request. The last three name the row and field it is about, if it is about one.</summary>
/// <param name="Error">One of <see cref="SyncErrors"/>.</param>
/// <param name="Message">What is wrong, for a log.</param>
public sealed record SyncError(string Error, string Message, string? Table = null, Guid? Id = null, string? Field = null);

/// <summary>Why the server refuses a request. README.md says what the app does for each.</summary>
public static class SyncErrors
{
    public const string Malformed = "malformed";
    public const string UnknownField = "unknown_field";
    public const string InvalidValue = "invalid_value";
    public const string TooLarge = "too_large";
    public const string ClockAhead = "clock_ahead";
    public const string OtherDevice = "other_device";
    public const string TimerRunning = "timer_running";
    public const string UnknownVersion = "unknown_version";
    public const string NotAllowed = "not_allowed";
}

public sealed class SyncException(SyncError error, Exception? inner = null) : Exception(error.Message, inner)
{
    public SyncError Error { get; } = error;
}
