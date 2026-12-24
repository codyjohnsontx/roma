using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Roma.App.Days;
using Roma.Storage;

namespace Roma.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = OpenMainWindow(RomaDatabase.DefaultPath);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Opens the database and makes the main window with the day list and the past days.
    /// The window shows the reason instead when the database cannot be opened.
    /// </summary>
    public static MainWindow OpenMainWindow(string databasePath) => OpenMainWindow(databasePath, TimeProvider.System);

    public static MainWindow OpenMainWindow(string databasePath, TimeProvider time)
    {
        var window = new MainWindow();
        try
        {
            var store = ChecklistStore.Load(RomaDatabase.Open(databasePath, time));
            window.Content = new MainView { DataContext = new DayListViewModel(store) };
        }
        catch (RomaDatabaseException e)
        {
            window.Content = new SelectableTextBlock { Text = e.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24) };
        }

        return window;
    }
}
