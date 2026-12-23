using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Roma.Storage;

/// <summary>The local database file, opened and migrated.</summary>
public sealed class RomaDatabase
{
    private static readonly TimeSpan MigrationTimeout = TimeSpan.FromSeconds(30);

    private readonly DbContextOptions<RomaDbContext> _options;
    private readonly TimeProvider _time;

    private RomaDatabase(string path, TimeProvider time)
    {
        FilePath = path;
        _time = time;
        // Without pooling the file is released as soon as a context is done with it.
        var connection = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false };
        _options = new DbContextOptionsBuilder<RomaDbContext>().UseSqlite(connection.ToString()).Options;
    }

    /// <summary>
    /// The database in the per-user app data folder: ~/Library/Application Support/Roma on a Mac,
    /// %LOCALAPPDATA%\Roma on Windows and ~/.local/share/Roma on Linux.
    /// </summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "Roma",
        "roma.db");

    public string FilePath { get; }

    /// <summary>This computer's device id, made when the database is first opened.</summary>
    public Guid DeviceId { get; private set; }

    /// <summary>
    /// Opens the database, making the file if it is missing and applying new migrations.
    /// A file that cannot be opened or migrated is left in place, never deleted or replaced.
    /// </summary>
    /// <exception cref="RomaDatabaseException">The database cannot be opened or migrated.</exception>
    public static RomaDatabase Open(string path, TimeProvider time)
    {
        try
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var database = new RomaDatabase(path, time);
            database.Migrate();
            database.DeviceId = database.ReadOrMakeDeviceId();
            return database;
        }
        catch (Exception e) when (e is not RomaDatabaseException)
        {
            throw new RomaDatabaseException(path, e is OperationCanceledException ? "another copy of Roma is updating it, or an earlier update was cut short" : e.Message, e);
        }
    }

    public RomaDbContext CreateContext() => new(_options, DeviceId, _time);

    /// <summary>Loads the checklist and keeps what is needed to save its changes.</summary>
    public ChecklistStore LoadChecklist() => new(this, _time);

    private void Migrate()
    {
        using var context = CreateContext();
        if (context.Database.GetAppliedMigrations().Except(context.Database.GetMigrations()).Any())
        {
            throw new RomaDatabaseException(FilePath, "it was made by a newer version of Roma");
        }

        if (context.Database.GetPendingMigrations().Any())
        {
            // The synchronous Migrate waits forever for a migration lock that a crash left behind.
            using var timeout = new CancellationTokenSource(MigrationTimeout);
            Task.Run(() => context.Database.MigrateAsync(timeout.Token)).GetAwaiter().GetResult();
        }
    }

    private Guid ReadOrMakeDeviceId()
    {
        using var context = CreateContext();
        // One statement, so two copies of the app starting together agree on the id.
        context.Database.ExecuteSql(
            $"INSERT OR IGNORE INTO LocalDevice (Key, DeviceId) VALUES ({LocalDevice.OnlyKey}, {Guid.NewGuid()})");
        return context.Set<LocalDevice>().AsNoTracking().Single().DeviceId;
    }
}

/// <summary>The local database could not be opened or migrated. The file was left as it was.</summary>
public sealed class RomaDatabaseException(string path, string reason, Exception? inner = null)
    : Exception($"Roma could not open its database at {path}: {reason.TrimEnd('.')}. The file was not deleted or replaced.", inner)
{
    public string DatabasePath { get; } = path;
}
