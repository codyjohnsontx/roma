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
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);

        Assert.Equal(Path.Combine(appData, "Roma", "roma.db"), RomaDatabase.DefaultPath);
        Assert.True(Path.IsPathFullyQualified(RomaDatabase.DefaultPath));
    }
}
