using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Roma.Storage.Tests;

public class RomaDatabaseTests : TempDatabase
{
    [Fact]
    public void Opening_makes_a_missing_file_and_applies_every_migration()
    {
        using var context = Open().CreateContext();

        Assert.True(File.Exists(DbPath));
        Assert.Empty(context.Database.GetPendingMigrations());
        Assert.NotEmpty(context.Database.GetAppliedMigrations());
    }

    [Fact]
    public void Opening_migrates_an_empty_file()
    {
        File.WriteAllBytes(DbPath, []);

        using var context = Open().CreateContext();

        Assert.Empty(context.Database.GetPendingMigrations());
        Assert.Empty(context.Sections);
    }

    [Fact]
    public void The_migrations_match_the_model()
    {
        using var context = Open().CreateContext();

        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void The_device_id_is_made_once_and_kept()
    {
        var first = Open().DeviceId;

        Assert.NotEqual(Guid.Empty, first);
        Assert.Equal(first, Open().DeviceId);
    }

    [Fact]
    public void A_file_that_is_not_a_database_gives_a_clear_error_and_is_kept()
    {
        var content = new string('x', 5000);
        File.WriteAllText(DbPath, content);

        var error = Assert.Throws<RomaDatabaseException>(Open);

        Assert.Equal(DbPath, error.DatabasePath);
        Assert.Contains(DbPath, error.Message);
        Assert.Contains("not a database", error.Message);
        Assert.Equal(content, File.ReadAllText(DbPath));
    }

    [Fact]
    public void A_path_that_cannot_be_opened_gives_a_clear_error()
    {
        Directory.CreateDirectory(DbPath);

        Assert.Contains(DbPath, Assert.Throws<RomaDatabaseException>(Open).Message);
        Assert.True(Directory.Exists(DbPath));
    }

    [Fact]
    public void A_failed_migration_gives_a_clear_error_and_keeps_the_data()
    {
        Sql("CREATE TABLE Section (Mine TEXT); INSERT INTO Section VALUES ('keep me')");

        var error = Assert.Throws<RomaDatabaseException>(Open);

        Assert.Contains("already exists", error.Message);
        Assert.Equal("keep me", Sql("SELECT Mine FROM Section"));
        Assert.Equal(0L, Sql("SELECT count(*) FROM sqlite_master WHERE name = 'RoutineItem'"));
    }

    [Fact]
    public async Task An_update_cut_short_by_a_crash_does_not_block_the_next_start()
    {
        LeaveMigrationLockRow();
        File.WriteAllBytes(DbPath + ".lock", []);
        var stop = TestContext.Current.CancellationToken;

        var database = await Task.Run(Open, stop).WaitAsync(TimeSpan.FromSeconds(20), stop);

        using var context = database.CreateContext();
        Assert.Empty(context.Database.GetPendingMigrations());
        Assert.Equal("keep me", Sql("SELECT Text FROM Mine"));
    }

    [Fact]
    public void An_update_running_in_another_copy_gives_a_clear_error_and_is_left_alone()
    {
        LeaveMigrationLockRow();

        using (new FileStream(DbPath + ".lock", FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            var error = Assert.Throws<RomaDatabaseException>(() => RomaDatabase.Open(DbPath, Clock, TimeSpan.FromMilliseconds(300)));

            Assert.Contains("another copy of Roma is updating it", error.Message);
            Assert.Equal(1L, Sql("SELECT count(*) FROM __EFMigrationsLock"));
            Assert.Equal(0L, Sql("SELECT count(*) FROM sqlite_master WHERE name = 'Section'"));
        }

        using var context = Open().CreateContext();
        Assert.Empty(context.Database.GetPendingMigrations());
    }

    [Fact]
    public void Opening_waits_for_another_copy_even_when_no_migration_is_pending()
    {
        // The other copy may be a newer version that is about to add its own migration.
        Open();

        using (new FileStream(DbPath + ".lock", FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            var error = Assert.Throws<RomaDatabaseException>(() => RomaDatabase.Open(DbPath, Clock, TimeSpan.FromMilliseconds(300)));

            Assert.Contains("another copy of Roma is updating it", error.Message);
        }
    }

    /// <summary>The state EF Core leaves in the file while it migrates, beside a table with data.</summary>
    private void LeaveMigrationLockRow() => Sql(
        """
        CREATE TABLE Mine (Text TEXT);
        INSERT INTO Mine VALUES ('keep me');
        CREATE TABLE __EFMigrationsLock (Id INTEGER NOT NULL CONSTRAINT PK___EFMigrationsLock PRIMARY KEY, Timestamp TEXT NOT NULL);
        INSERT INTO __EFMigrationsLock VALUES (1, '2026-12-22 00:00:00');
        """);

    [Fact]
    public void A_database_from_a_newer_version_is_refused_and_kept()
    {
        Open();
        Sql("INSERT INTO __EFMigrationsHistory VALUES ('99990101000000_Later', '99.0.0')");

        Assert.Contains("newer version", Assert.Throws<RomaDatabaseException>(Open).Message);
        Assert.Equal(1L, Sql("SELECT count(*) FROM __EFMigrationsHistory WHERE MigrationId LIKE '9999%'"));
    }

    [Fact]
    public void The_default_file_is_in_the_per_user_app_data_folder()
    {
        // Only the path is read here; the real folder is never opened by a test.
        // The expected folders are the ones the README gives for each system.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string folder;
        if (OperatingSystem.IsWindows())
        {
            folder = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!, "Roma");
        }
        else if (OperatingSystem.IsMacOS())
        {
            folder = $"{home}/Library/Application Support/Roma";
        }
        else
        {
            var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            folder = Path.IsPathRooted(dataHome) ? Path.Combine(dataHome, "Roma") : $"{home}/.local/share/Roma";
        }

        Assert.Equal(Path.Combine(folder, "roma.db"), RomaDatabase.DefaultPath);
    }
}
