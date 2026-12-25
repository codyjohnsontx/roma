using System.Text.Json;

namespace Roma.Core.Sync;

/// <summary>
/// How two copies of a row become one. The server uses it for a push and the app for a pull.
/// Each field is merged on its own: the later change wins, and the device id breaks a tie. That puts all changes to
/// a field in one fixed order and keeps the last, so the same changes give the same row whatever order they arrive in,
/// however they are grouped, and however often they are repeated.
/// Deleting sets a field that no change ever clears, so a deleted row stays deleted, also when another field
/// is changed later.
/// </summary>
public static class SyncMerge
{
    /// <summary>
    /// The merged row. It is <paramref name="stored"/> itself when <paramref name="incoming"/> brings nothing new.
    /// </summary>
    public static SyncRow Merge(SyncRow? stored, SyncRow incoming)
    {
        if (stored is null)
        {
            return incoming;
        }

        if (stored.Table != incoming.Table || stored.Id != incoming.Id)
        {
            throw new ArgumentException("Only two copies of the same row can be merged.", nameof(incoming));
        }

        var newer = stored.Table.InsertOnly
            ? []
            : incoming.Fields.Where(f => !stored.Fields.TryGetValue(f.Key, out var mine) || Compare(f.Value, mine) > 0).ToList();
        if (newer.Count == 0)
        {
            return stored;
        }

        var fields = stored.Fields.ToDictionary();
        foreach (var (name, change) in newer)
        {
            fields[name] = change;
        }

        return stored with { Fields = fields };
    }

    private static int Compare(FieldChange a, FieldChange b)
    {
        var order = (a.ChangedAtUtc, a.DeviceId).CompareTo((b.ChangedAtUtc, b.DeviceId));
        // A device gives each change to a field its own time. Only a copied data folder could make two that differ
        // in nothing but the value, and then any fixed order will do.
        return order != 0 ? order : string.CompareOrdinal(Text(a.Value), Text(b.Value));
    }

    private static string Text(object? value) => JsonSerializer.Serialize(value, SyncJson.Options);
}
