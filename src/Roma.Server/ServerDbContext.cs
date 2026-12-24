using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
using Roma.Data;

namespace Roma.Server;

/// <summary>
/// Every account's synced rows, in Postgres: the shared tables plus the account each row belongs to.
/// Unlike the desktop's context, saving stamps nothing, because the device that made a change has already stamped it.
/// Normal reads hide deleted rows and do not filter by account.
/// </summary>
public sealed class ServerDbContext(DbContextOptions<ServerDbContext> options) : DbContext(options)
{
    /// <summary>The account a row belongs to (GUID). Only the server has this column.</summary>
    public const string UserId = "UserId";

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
        }

        modelBuilder.Entity<RoutineCheck>().HasIndex(UserId, nameof(RoutineCheck.RoutineItemId), nameof(RoutineCheck.Day)).IsUnique();
    }
}
