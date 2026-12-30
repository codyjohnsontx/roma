using Avalonia;

namespace Roma.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must stay the first thing the app does: see OwnTextLibrary.
        OwnTextLibrary.LoadFirst();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App.App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
