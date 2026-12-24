using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Roma.Core.Days;
using Roma.Core.Timers;

namespace Roma.Storage;

/// <summary>
/// The synced tables, and the local tables that stay on this computer. Saving stamps every local change
/// to a synced row with this device's id and the per-field clock, and turns deletes into the deleted marker. Write through <see cref="DbContext.SaveChanges()"/>:
/// ExecuteUpdate, ExecuteDelete and raw SQL skip the stamps.
/// A row that changed since it was read fails with <see cref="DbUpdateConcurrencyException"/>; read it again in a new context.
/// </summary>
public sealed class RomaDbContext : DbContext
{
    private readonly Guid _deviceId;
    private readonly TimeProvider _time;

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

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcConverter>();
        // Enums are stored by name, so reordering one never changes the meaning of stored rows.
        configurationBuilder.Properties<ItemKind>().HaveConversion<string>();
        configurationBuilder.Properties<TimerKind>().HaveConversion<string>();
        configurationBuilder.Properties<TimerRunState>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // No foreign keys: sync may bring a row before the row it points to.
        Synced<Section>(modelBuilder);
        Synced<RoutineItem>(modelBuilder).ComplexProperty(i => i.TimerSetup, MapSetup);
        Synced<RoutineCheck>(modelBuilder).HasIndex(c => new { c.RoutineItemId, c.Day }).IsUnique();
        Synced<OneOffItem>(modelBuilder).ComplexProperty(i => i.TimerSetup, MapSetup);
        Synced<TimerRun>(modelBuilder).ComplexProperty(r => r.Setup, MapSetup);
        Synced<TimeEntry>(modelBuilder);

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

    private static EntityTypeBuilder<T> Synced<T>(ModelBuilder modelBuilder)
        where T : class
    {
        var row = modelBuilder.Entity<T>();
        row.ToTable(typeof(T).Name);
        row.Property<Guid>("Id").ValueGeneratedNever();
        row.Property<Guid>(SyncColumns.DeviceId);
        row.Property<bool>(SyncColumns.IsDeleted);
        row.Property<long?>(SyncColumns.ServerVersion);
        row.Property<Dictionary<string, DateTime>>(SyncColumns.FieldClock)
            .IsRequired()
            // The whole clock is written on each save, so a save over a row changed since it was read must fail.
            .IsConcurrencyToken()
            .HasConversion(
                clock => JsonSerializer.Serialize(clock, JsonSerializerOptions.Default),
                json => JsonSerializer.Deserialize<Dictionary<string, DateTime>>(json, JsonSerializerOptions.Default)!,
                // A clock is replaced, never changed in place, so comparing references is enough.
                new ValueComparer<Dictionary<string, DateTime>>((a, b) => ReferenceEquals(a, b), c => c.GetHashCode(), c => c));
        row.HasQueryFilter(r => !EF.Property<bool>(r, SyncColumns.IsDeleted));
        return row;
    }

    // The properties have no setters, so EF Core maps them only when named.
    private static void MapSetup(ComplexPropertyBuilder<TimerSetup> setup)
    {
        setup.Property(s => s.Kind);
        setup.Property(s => s.FocusMinutes);
        setup.Property(s => s.BreakMinutes);
        setup.Property(s => s.Rounds);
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

        clock.CurrentValue = times;
        entry.Property(SyncColumns.DeviceId).CurrentValue = _deviceId;
    }

    private static bool IsClocked(string property) =>
        property is not (SyncColumns.DeviceId or SyncColumns.ServerVersion or SyncColumns.FieldClock);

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

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        value => CheckUtc(value),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
    {
        private static DateTime CheckUtc(DateTime value) => value.Kind == DateTimeKind.Utc
            ? value
            : throw new ArgumentException($"Stored times must be UTC, but this one is {value.Kind}.");
    }
}
