using Microsoft.EntityFrameworkCore;
using Roma.Server;

// Any fixed number works, as long as every copy uses the same one.
const long MigrationLock = 7_662_001;

var builder = WebApplication.CreateBuilder(args);

// At its normal level ASP.NET Core logs every address, and during a sign-in those hold codes.
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

// The connection string is read when a context is first used, so /health answers while the database is down.
builder.Services.AddDbContext<ServerDbContext>((services, options) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    options.UseNpgsql(configuration.GetConnectionString("Roma"))
        // The dotnet ef tool uses the first, MigrateAsync the second.
        .UseSeeding((database, _) => Accounts.AddOwner(database, configuration))
        .UseAsyncSeeding((database, _, _) =>
        {
            Accounts.AddOwner(database, configuration);
            return Task.CompletedTask;
        });
});
builder.Services.AddSignIn();
builder.Services.AddSync();

var app = builder.Build();

// After Build, where the dotnet ef tool stops, so that adding a migration needs no settings.
Settings.Check(app.Configuration);

// Google's callback and OpenIddict's addresses are built from the request's own address. With PublicHost set they come
// only from that setting, so nothing a caller sends can change them and no forwarded header is needed.
if (app.Configuration[Settings.PublicHost] is { Length: > 0 } publicHost)
{
    app.Use((context, next) =>
    {
        context.Request.Scheme = Uri.UriSchemeHttps;
        context.Request.Host = new HostString(publicHost);
        return next(context);
    });
}

app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/health", () => Health.Ok);
app.MapSignIn();
app.MapSync();

if (bool.TryParse(app.Configuration[Settings.MigrateOnStart], out var migrate) && migrate)
{
    try
    {
        await using var scope = app.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ServerDbContext>().Database;
        // Of two copies starting at once, the second waits here for the first. EF Core's own lock ends with each
        // migration's transaction, so with several migrations it does not keep the copies apart.
        await database.OpenConnectionAsync();
        await database.ExecuteSqlAsync($"SELECT pg_advisory_lock({MigrationLock})");
        await database.MigrateAsync();
        // The connection goes back to the pool still open, so it has to give the lock up itself.
        await database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({MigrationLock})");
    }
    catch (Exception error)
    {
        throw new InvalidOperationException(
            "The server stopped because MigrateOnStart is true and it could not reach or migrate the database. It tries again at the next start.", error);
    }
}

await app.RunAsync();
