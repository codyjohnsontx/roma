using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Roma.App.Tests;

public sealed class DatabaseStartTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("roma-app-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [AvaloniaFact]
    public void Starting_makes_the_database()
    {
        var path = Path.Combine(_folder, "Roma", "roma.db");

        var window = App.OpenMainWindow(path);

        Assert.True(File.Exists(path));
        Assert.Null(window.Content);
    }

    [AvaloniaFact]
    public void A_database_that_cannot_be_opened_is_explained_in_the_window()
    {
        var path = Path.Combine(_folder, "roma.db");
        File.WriteAllText(path, "This is not a database.");

        var window = App.OpenMainWindow(path);

        Assert.Contains(path, Assert.IsType<SelectableTextBlock>(window.Content).Text);
        Assert.Equal("This is not a database.", File.ReadAllText(path));
    }

    [Fact]
    public void The_desktop_app_does_not_ship_the_Postgres_driver()
    {
        var packages = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Roma.App.Tests.deps.json"));

        Assert.Contains("Sqlite", packages);
        Assert.DoesNotContain("Npgsql", packages, StringComparison.OrdinalIgnoreCase);
    }
}
