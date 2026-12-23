using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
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

    /// <summary>Opens the database and makes the main window, which shows the reason when the database cannot be opened.</summary>
    public static MainWindow OpenMainWindow(string databasePath)
    {
        var window = new MainWindow();
        try
        {
            RomaDatabase.Open(databasePath, TimeProvider.System);
        }
        catch (RomaDatabaseException e)
        {
            window.Content = new SelectableTextBlock { Text = e.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24) };
        }

        return window;
    }
}
