using Avalonia.Controls;
using Roma.App.DeviceTests;

namespace Roma.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(INotificationDeviceTest? notificationDeviceTest)
        : this()
    {
        // Temporary: the Mac notification device test.
        if (notificationDeviceTest is not null)
        {
            Content = new NotificationDeviceTestPanel(notificationDeviceTest);
        }
    }
}
