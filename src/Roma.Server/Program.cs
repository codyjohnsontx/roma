using Microsoft.EntityFrameworkCore;
using Roma.Server;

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

app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/health", () => Health.Ok);
app.MapSignIn();
app.MapSync();

app.Run();
