using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using OpenIddict.EntityFrameworkCore.Models;
using Roma.Core.Days;
using Roma.Data;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Roma.Server;

/// <summary>
/// The server's Postgres database: the accounts, OpenIddict's own tables, and every account's synced rows,
/// which are the shared tables plus the account each row belongs to and the device that last changed each field.
/// Unlike the desktop's context, saving stamps nothing, because the device that made a change has already stamped it.
/// Normal reads hide deleted rows and do not filter by account.
/// </summary>
public sealed class ServerDbContext(DbContextOptions<ServerDbContext> options) : DbContext(options)
{
    /// <summary>The account a row belongs to (GUID). Only the server has this column.</summary>
    public const string UserId = "UserId";

    /// <summary>
    /// A JSON map from field name to the device that last changed it, next to the times in <see cref="SyncColumns.FieldClock"/>.
    /// The row's one device id is not enough to break a tie between two changes to the same field.
    /// </summary>
    public const string FieldDevices = "FieldDevices";

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        SyncedModel.AddConventions(configurationBuilder);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        SyncedModel.AddTables(modelBuilder);
        foreach (var table in modelBuilder.Model.GetEntityTypes().Where(t => t.FindProperty(SyncColumns.FieldClock) is not null).ToList())
        {
            var row = modelBuilder.Entity(table.ClrType);
            row.Property<Guid>(UserId);
            // Devices make the ids, so one account's row must never collide with another's.
            row.HasKey(UserId, "Id");
            row.Property(SyncColumns.ServerVersion).IsRequired();
            row.Property(SyncColumns.FieldClock).HasColumnType("jsonb");
            row.Property<Dictionary<string, Guid>>(FieldDevices).IsRequired().HasColumnType("jsonb").HasConversion(
                devices => JsonSerializer.Serialize(devices, JsonSerializerOptions.Default),
                json => JsonSerializer.Deserialize<Dictionary<string, Guid>>(json, JsonSerializerOptions.Default)!,
                // Replaced, never changed in place, like the clock.
                new ValueComparer<Dictionary<string, Guid>>((a, b) => ReferenceEquals(a, b), d => d.GetHashCode(), d => d));
            // A pull reads an account's rows in this order.
            row.HasIndex(UserId, SyncColumns.ServerVersion);
        }

        modelBuilder.Entity<RoutineCheck>().HasIndex(UserId, nameof(RoutineCheck.RoutineItemId), nameof(RoutineCheck.Day)).IsUnique();

        modelBuilder.Entity<User>(user =>
        {
            user.ToTable(nameof(User));
            user.HasIndex(u => u.GoogleSubject).IsUnique();
            user.Property(u => u.CreatedAtUtc).HasDefaultValueSql("now()");
            user.Property(u => u.LastServerVersion).HasDefaultValue(0L);
        });
        modelBuilder.Entity<AllowedUser>(allowed =>
        {
            allowed.ToTable(nameof(AllowedUser));
            allowed.HasKey(a => a.Email);
            // People are added by hand in SQL, so an email is all a row needs.
            allowed.Property(a => a.AddedAtUtc).HasDefaultValueSql("now()");
        });

        modelBuilder.UseOpenIddict();
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreApplication>().HasData(DesktopClient);
    }

    /// <summary>
    /// The only client that can sign in. The migrations insert it, so a change here needs a new migration.
    /// It has no secret, because a desktop app cannot keep one.
    /// </summary>
    private static OpenIddictEntityFrameworkCoreApplication DesktopClient => new()
    {
        Id = "roma-desktop",
        ConcurrencyToken = "1",
        ClientId = "roma-desktop",
        DisplayName = "Roma",
        ClientType = ClientTypes.Public,
        // OpenIddict lets a native client add any port to a loopback address, and nothing else about it may differ.
        ApplicationType = ApplicationTypes.Native,
        RedirectUris = JsonSerializer.Serialize(new[] { "http://127.0.0.1/" }),
        ConsentType = ConsentTypes.Implicit,
        Permissions = JsonSerializer.Serialize(new[]
        {
            Permissions.Endpoints.Authorization,
            Permissions.Endpoints.Token,
            Permissions.Endpoints.Revocation,
            Permissions.GrantTypes.AuthorizationCode,
            Permissions.GrantTypes.RefreshToken,
            Permissions.ResponseTypes.Code,
            Permissions.Scopes.Email,
        }),
    };
}
