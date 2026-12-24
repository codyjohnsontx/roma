using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Roma.App.Days;
using Xunit;

namespace Roma.App.Tests;

public sealed class DatabaseStartTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("roma-app-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [AvaloniaFact]
    public void Starting_makes_the_database_and_shows_the_day_list()
    {
        var path = Path.Combine(_folder, "Roma", "roma.db");

        var window = App.OpenMainWindow(path);

        Assert.True(File.Exists(path));
        Assert.Single(Assert.IsType<MainView>(window.Content).GetLogicalDescendants().OfType<DayListView>());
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
}
