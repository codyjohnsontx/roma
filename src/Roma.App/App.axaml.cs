using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Roma.App.DeviceTests;

namespace Roma.App;

public partial class App : Application
{
    /// <summary>
    /// Temporary: set by the Mac app before start to show the notification
    /// device test. Null on Linux and Windows, which hides it.
    /// </summary>
    public static INotificationDeviceTest? NotificationDeviceTest { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(NotificationDeviceTest);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
