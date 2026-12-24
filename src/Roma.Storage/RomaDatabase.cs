using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Roma.Core.Timers;

namespace Roma.Storage;

/// <summary>The local database file, opened and migrated.</summary>
public sealed class RomaDatabase
{
    private const int SaveAttempts = 5;
    private static readonly TimeSpan MigrationLockTimeout = TimeSpan.FromSeconds(30);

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

    /// <summary>The database in the per-user app data folder. The README lists the folder for each system.</summary>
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
    public static RomaDatabase Open(string path, TimeProvider time) => Open(path, time, MigrationLockTimeout);

    internal static RomaDatabase Open(string path, TimeProvider time, TimeSpan migrationLockTimeout)
    {
        try
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var database = new RomaDatabase(path, time);
            // Held from the version check on, so a newer copy cannot migrate the file partway through this start.
            using var migrationLock = database.TakeMigrationLock(migrationLockTimeout);
            database.Migrate();
            database.DeviceId = database.ReadOrMakeDeviceId();
            return database;
        }
        catch (Exception e) when (e is not RomaDatabaseException)
        {
            throw new RomaDatabaseException(path, e.Message, e);
        }
    }

    public RomaDbContext CreateContext() => new(_options, DeviceId, _time);

    private void Migrate()
    {
        using var context = CreateContext();
        if (context.Database.GetAppliedMigrations().Except(context.Database.GetMigrations()).Any())
        {
            throw new RomaDatabaseException(FilePath, "it was made by a newer version of Roma");
        }

        if (context.Database.GetPendingMigrations().Any())
        {
            if (File.Exists(FilePath))
            {
                // EF Core's own lock is a row that a crash leaves behind, and it would block every later start.
                // Holding the file lock means no other copy is migrating, so a row found here is stale.
                context.Database.ExecuteSql($"DROP TABLE IF EXISTS __EFMigrationsLock");
            }

            context.Database.Migrate();
        }
    }

    private FileStream TakeMigrationLock(TimeSpan timeout)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException e) when (IsHeldElsewhere(e))
            {
                if (waited.Elapsed >= timeout)
                {
                    throw new RomaDatabaseException(FilePath, "another copy of Roma is updating it", e);
                }

                Thread.Sleep(100);
            }
        }
    }

    private static bool IsHeldElsewhere(IOException e)
    {
        const int windowsSharingViolation = unchecked((int)0x80070020);
        const int linuxWouldBlock = 11;
        const int macWouldBlock = 35;
        return e.HResult is windowsSharingViolation or linuxWouldBlock or macWouldBlock;
    }

    private Guid ReadOrMakeDeviceId()
    {
        using var context = CreateContext();
        // Keeps the id from the first start. The migration lock is still held, so copies starting together agree on it.
        context.Database.ExecuteSql(
            $"INSERT OR IGNORE INTO LocalDevice (Key, DeviceId) VALUES ({LocalDevice.OnlyKey}, {Guid.NewGuid()})");
        return context.Set<LocalDevice>().AsNoTracking().Single().DeviceId;
    }

    /// <summary>
    /// Saves all rows of a timer update in one transaction. When another writer changes or adds one of the rows
    /// during the save, it reads the rows again and retries, because the engine reports each update only once.
    /// If it throws, nothing was saved; save the same update again before any later one.
    /// </summary>
    public void Save(TimerUpdate update)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var context = CreateContext();
            foreach (var row in update.Rows)
            {
                context.Put(row);
            }

            try
            {
                context.SaveChanges();
                return;
            }
            catch (DbUpdateException e) when (attempt < SaveAttempts && IsOtherWriter(e))
            {
            }
        }
    }

    private static bool IsOtherWriter(DbUpdateException e)
    {
        // A row that another writer added after this save looked for it breaks a unique constraint.
        const int sqliteConstraint = 19;
        return e is DbUpdateConcurrencyException || e.InnerException is SqliteException { SqliteErrorCode: sqliteConstraint };
    }
}

/// <summary>The local database could not be opened or migrated. The file was not deleted or replaced.</summary>
public sealed class RomaDatabaseException(string path, string reason, Exception? inner = null)
    : Exception($"Roma could not open its database at {path}: {reason.TrimEnd('.')}. The file was not deleted or replaced.", inner)
{
    public string DatabasePath { get; } = path;
}
