namespace Roma.Storage;

/// <summary>The account this computer's list belongs to. There is none until somebody signs in for the first time.</summary>
/// <param name="Id">The server's fixed id for the account, the <c>sub</c> of its tokens.</param>
/// <param name="Email">The email at the last sync, only to show.</param>
/// <param name="Since">The last server version this computer has pulled from the account.</param>
/// <param name="LastSyncedAtUtc">When the last sync finished, by this computer's clock.</param>
public sealed record SyncAccount(string Id, string? Email, long Since, DateTime? LastSyncedAtUtc);

/// <summary>The stored form of <see cref="SyncAccount"/>, in a table with at most one row that is never synced.</summary>
internal sealed class SyncAccountRow
{
    public const int OnlyKey = 1;

    public int Key { get; init; } = OnlyKey;
    public required string AccountId { get; set; }
    public string? Email { get; set; }
    public long Since { get; set; }
    public DateTime? LastSyncedAtUtc { get; set; }
}
