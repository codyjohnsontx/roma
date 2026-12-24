using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Roma.Core.Days;
using Roma.Core.Timers;
using Roma.Data;

namespace Roma.Storage;

/// <summary>
/// The synced tables, and the local tables that stay on this computer. Saving stamps every local change
/// to a synced row with this device's id and the per-field clock, and turns deletes into the deleted marker. Write through <see cref="DbContext.SaveChanges()"/>:
/// ExecuteUpdate, ExecuteDelete and raw SQL skip the stamps. The stamp also puts the row in the queue of rows to send,
/// in the same transaction as the change. Only <see cref="LocalSyncStore"/>, which brings stamps from the server, saves without it.
/// A row that changed since it was read fails with <see cref="DbUpdateConcurrencyException"/>; read it again in a new context.
/// </summary>
public sealed class RomaDbContext : DbContext
{
    private readonly Guid _deviceId;
    private readonly TimeProvider _time;
    private bool _isStamped;

    internal RomaDbContext(DbContextOptions<RomaDbContext> options, Guid deviceId, TimeProvider time)
        : base(options)
    {
        _deviceId = deviceId;
        _time = time;
    }

    public DbSet<Section> Sections => Set<Section>();
    public DbSet<RoutineItem> RoutineItems => Set<RoutineItem>();
    public DbSet<RoutineCheck> RoutineChecks => Set<RoutineCheck>();
    public DbSet<OneOffItem> OneOffItems => Set<OneOffItem>();
    public DbSet<TimerRun> TimerRuns => Set<TimerRun>();
    public DbSet<TimeEntry> TimeEntries => Set<TimeEntry>();

    /// <summary>
    /// Adds the row, or copies its changed fields onto the stored row with the same id.
    /// The row types are immutable, so this is how a changed copy is written.
    /// A deleted row takes the changes and stays deleted.
    /// </summary>
    /// <param name="row">The row to write.</param>
    /// <param name="baseline">
    /// The row as the caller last knew it. Fields that do not differ from it keep their stored value,
    /// which another copy of the app may have changed. Without it every field of the row is written.
    /// </param>
    public void Put(object row, object? baseline = null)
    {
        if (FindStored(row) is { } stored)
        {
            var from = Entry(row);
            var known = baseline is null ? null : Entry(baseline);
            // The setup object is replaced, never written into, because other rows and the presets may share it.
            foreach (var setup in Entry(stored).ComplexProperties)
            {
                var value = from.ComplexProperty(setup.Metadata.Name).CurrentValue;
                if (known is null || !Equals(known.ComplexProperty(setup.Metadata.Name).CurrentValue, value))
                {
                    setup.CurrentValue = value;
                }
            }

            foreach (var field in Entry(stored).Properties.Where(p => !p.Metadata.IsShadowProperty() && !p.Metadata.IsPrimaryKey()))
            {
                var value = from.Property(field.Metadata.Name).CurrentValue;
                if (known is null || !Equals(known.Property(field.Metadata.Name).CurrentValue, value))
                {
                    field.CurrentValue = value;
                }
            }
        }
        else
        {
            Add(row);
        }
    }

    /// <summary>Marks the row with the same id as deleted, if there is one that is not marked yet.</summary>
    public void Delete(object row)
    {
        if (FindStored(row) is { } stored)
        {
            Entry(stored).Property(SyncColumns.IsDeleted).CurrentValue = true;
        }
    }

    /// <summary>Saves rows that already have the stamps of the devices that changed them.</summary>
    internal void SaveSynced()
    {
        _isStamped = true;
        try
        {
            SaveChanges();
        }
        finally
        {
            _isStamped = false;
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampChanges();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampChanges();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        SyncedModel.AddConventions(configurationBuilder);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        SyncedModel.AddTables(modelBuilder);
        modelBuilder.Entity<RoutineCheck>().HasIndex(c => new { c.RoutineItemId, c.Day }).IsUnique();
        foreach (var table in modelBuilder.Model.GetEntityTypes().Where(t => t.FindProperty(SyncColumns.FieldClock) is not null).ToList())
        {
            var row = modelBuilder.Entity(table.ClrType);
            row.Property<SendState>(LocalColumns.SendState).HasConversion<string>();
            row.Property<Dictionary<string, Guid>>(LocalColumns.FieldDevices).IsRequired().HasConversion(
                devices => JsonSerializer.Serialize(devices, JsonSerializerOptions.Default),
                json => JsonSerializer.Deserialize<Dictionary<string, Guid>>(json, JsonSerializerOptions.Default)!,
                // Replaced, never changed in place, like the clock.
                new ValueComparer<Dictionary<string, Guid>>((a, b) => ReferenceEquals(a, b), d => d.GetHashCode(), d => d));
        }

        modelBuilder.Entity<SyncAccountRow>(account =>
        {
            account.ToTable("SyncAccount");
            account.HasKey(a => a.Key);
            account.Property(a => a.Key).ValueGeneratedNever();
            // Two open copies of Roma may pull at once, and the second must not store a page that the first has passed.
            account.Property(a => a.Since).IsConcurrencyToken();
        });

        modelBuilder.Entity<LocalDevice>(device =>
        {
            device.ToTable(nameof(LocalDevice));
            device.HasKey(d => d.Key);
            device.Property(d => d.Key).ValueGeneratedNever();
        });

        modelBuilder.Entity<CollapsedSection>(collapsed =>
        {
            collapsed.ToTable(nameof(CollapsedSection));
            collapsed.HasKey(c => c.SectionId);
            collapsed.Property(c => c.SectionId).ValueGeneratedNever();
        });
    }

    private object? FindStored(object row) => row switch
    {
        Section r => FindStored(Sections, r.Id),
        RoutineItem r => FindStored(RoutineItems, r.Id),
        RoutineCheck r => FindStored(RoutineChecks, r.Id),
        OneOffItem r => FindStored(OneOffItems, r.Id),
        TimerRun r => FindStored(TimerRuns, r.Id),
        TimeEntry r => FindStored(TimeEntries, r.Id),
        _ => throw new ArgumentException($"{row.GetType().Name} is not a synced row.", nameof(row)),
    };

    private static T? FindStored<T>(DbSet<T> table, Guid id)
        where T : class =>
        table.Local.FindEntry(id)?.Entity
        ?? table.IgnoreQueryFilters().SingleOrDefault(r => EF.Property<Guid>(r, "Id") == id);

    private void StampChanges()
    {
        if (_isStamped)
        {
            return;
        }

        var now = _time.GetUtcNow().UtcDateTime;
        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            if (entry.Metadata.FindProperty(SyncColumns.FieldClock) is not null
                && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            {
                Stamp(entry, now);
            }
        }
    }

    private void Stamp(EntityEntry entry, DateTime now)
    {
        var added = entry.State == EntityState.Added;
        CheckMayWrite(entry, added);
        if (entry.State == EntityState.Deleted)
        {
            entry.State = EntityState.Unchanged;
            entry.Property(SyncColumns.IsDeleted).CurrentValue = true;
            // The state change forgets which fields were edited before the row was removed.
            entry.DetectChanges();
        }

        var changed = entry.Properties
            .Where(p => IsClocked(p.Metadata.Name) && !p.Metadata.IsPrimaryKey())
            .Where(p => added ? p.CurrentValue is not (null or false) : p.IsModified)
            .Select(p => p.Metadata.Name)
            .Concat(entry.ComplexProperties
                .Where(p => added ? p.CurrentValue is not null : p.IsModified)
                .Select(p => p.Metadata.Name))
            .ToList();

        var clock = entry.Property(SyncColumns.FieldClock);
        var times = added ? [] : new Dictionary<string, DateTime>((Dictionary<string, DateTime>)clock.CurrentValue!);
        foreach (var field in changed)
        {
            // Always later than the stored time, so each save changes the clock that a stale save is checked against.
            times[field] = times.TryGetValue(field, out var last) && last >= now ? last.AddTicks(1) : now;
        }

        var devices = entry.Property(LocalColumns.FieldDevices);
        var writers = added ? [] : new Dictionary<string, Guid>((Dictionary<string, Guid>)devices.CurrentValue!);
        foreach (var field in changed)
        {
            writers[field] = _deviceId;
        }

        clock.CurrentValue = times;
        devices.CurrentValue = writers;
        entry.Property(LocalColumns.SendState).CurrentValue = SendState.Waiting;
        entry.Property(SyncColumns.DeviceId).CurrentValue = _deviceId;
    }

    private static bool IsClocked(string property) =>
        property is not (SyncColumns.DeviceId or SyncColumns.ServerVersion or SyncColumns.FieldClock
            or LocalColumns.FieldDevices or LocalColumns.SendState);

    private void CheckMayWrite(EntityEntry entry, bool added)
    {
        var table = entry.Metadata.ClrType.Name;
        if (!added && entry.Property(SyncColumns.FieldClock).CurrentValue is null)
        {
            throw new InvalidOperationException($"Load a {table} row before changing it, or use {nameof(Put)}, so its sync columns are kept.");
        }

        if (!added && entry.Entity is TimeEntry)
        {
            throw new InvalidOperationException("Time entries are only ever added.");
        }

        // These two rows name their own device, and only that device writes them.
        if (entry.Entity is TimerRun or TimeEntry
            && (Guid)(added ? entry.Property(SyncColumns.DeviceId).CurrentValue : entry.Property(SyncColumns.DeviceId).OriginalValue)! != _deviceId)
        {
            throw new InvalidOperationException($"Only the device that made a {table} row can write it.");
        }
    }
}
