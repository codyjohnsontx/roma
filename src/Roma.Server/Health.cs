namespace Roma.Server;

/// <summary>
/// The reply from <c>GET /health</c>. It never touches the database, so the server answers without one
/// and a frequent health check does not keep a sleeping database awake.
/// </summary>
public sealed record Health(string Status, string Checks, string DoesNotCheck)
{
    public static readonly Health Ok = new(
        "ok",
        "The server process is running and answers web requests.",
        "The database: whether one is set, can be reached or has its tables.");
}
