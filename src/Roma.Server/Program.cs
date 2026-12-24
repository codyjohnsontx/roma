using Microsoft.EntityFrameworkCore;
using Roma.Server;

var builder = WebApplication.CreateBuilder(args);

// The connection string is read when a context is first used, so the server starts without one.
builder.Services.AddDbContext<ServerDbContext>((services, options) =>
    options.UseNpgsql(services.GetRequiredService<IConfiguration>().GetConnectionString("Roma")));

var app = builder.Build();

app.MapGet("/health", () => Health.Ok);

app.Run();
