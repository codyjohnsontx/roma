using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Roma.App.Days;
using Roma.App.SignIn;
using Roma.App.Sync;
using Roma.Storage;

namespace Roma.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = OpenMainWindow(RomaDatabase.DefaultPath, TimeProvider.System, MakeAccount);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Opens the database and makes the main window with the day list and the past days.
    /// The window shows the reason instead when the database cannot be opened.
    /// </summary>
    public static MainWindow OpenMainWindow(string databasePath) => OpenMainWindow(databasePath, TimeProvider.System);

    /// <param name="makeAccount">Makes the sign-in for the window. Without it, or when it returns null, the app has none.</param>
    public static MainWindow OpenMainWindow(string databasePath, TimeProvider time, Func<Window, Account?>? makeAccount = null)
    {
        var window = new MainWindow();
        try
        {
            var store = ChecklistStore.Load(RomaDatabase.Open(databasePath, time));
            var account = makeAccount?.Invoke(window);
            var sync = account is null ? null : new Syncer(account, store.Sync, time);
            window.Content = new MainView { DataContext = new DayListViewModel(store, account) };
            if (account is not null)
            {
                window.Closed += (_, _) => sync!.Stop();
                window.Opened += async (_, _) => await account.Start();
            }
        }
        catch (RomaDatabaseException e)
        {
            window.Content = new SelectableTextBlock { Text = e.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24) };
        }

        return window;
    }

    private static Account? MakeAccount(Window window) => SignInServer.BuiltInAddress is { } address
        ? new Account(
            new SignInServer(address),
            new SystemTokenStore(Path.GetDirectoryName(RomaDatabase.DefaultPath)!),
            TimeProvider.System,
            page => window.Launcher.LaunchUriAsync(page))
        : null;
}
