using Avalonia;
using Roma.Mac.DeviceTests;

namespace Roma.Mac;

internal static class Program
{
    public static void Main(string[] args)
    {
        // Temporary: shows the notification device test in the window.
        App.App.NotificationDeviceTest = new MacNotificationDeviceTest();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App.App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
