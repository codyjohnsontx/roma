using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Roma.Core.Days;
using Roma.Core.Timers;

namespace Roma.Data;

/// <summary>
/// The synced tables, mapped the same way for every database. A context calls both methods
/// and then adds what only its own database has.
/// </summary>
public static class SyncedModel
{
    public static void AddConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcConverter>();
        // Enums are stored by name, so reordering one never changes the meaning of stored rows.
        configurationBuilder.Properties<ItemKind>().HaveConversion<string>();
        configurationBuilder.Properties<TimerKind>().HaveConversion<string>();
        configurationBuilder.Properties<TimerRunState>().HaveConversion<string>();
    }

    public static void AddTables(ModelBuilder modelBuilder)
    {
        // No foreign keys: sync may bring a row before the row it points to.
        Synced<Section>(modelBuilder);
        Synced<RoutineItem>(modelBuilder).ComplexProperty(i => i.TimerSetup, MapSetup);
        Synced<RoutineCheck>(modelBuilder);
        Synced<OneOffItem>(modelBuilder).ComplexProperty(i => i.TimerSetup, MapSetup);
        Synced<TimerRun>(modelBuilder).ComplexProperty(r => r.Setup, MapSetup);
        Synced<TimeEntry>(modelBuilder);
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

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        value => CheckUtc(value),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
    {
        private static DateTime CheckUtc(DateTime value) => value.Kind == DateTimeKind.Utc
            ? value
            : throw new ArgumentException($"Stored times must be UTC, but this one is {value.Kind}.");
    }
}
