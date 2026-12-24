namespace Roma.Server;

/// <summary>
/// The reply from <c>GET /health</c>. It never touches the database, so the server answers without one
/// and a frequent health check does not keep a sleeping database awake.
/// </summary>
public sealed record Health(string Status)
{
    public static readonly Health Ok = new("ok");
}
