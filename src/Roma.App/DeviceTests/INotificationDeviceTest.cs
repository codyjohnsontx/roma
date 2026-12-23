namespace Roma.App.DeviceTests;

/// <summary>
/// Temporary device test: finds out whether this build can post system
/// notifications. Only the Mac app provides one. Remove the DeviceTests
/// folders, the App.NotificationDeviceTest property and its use in
/// MainWindow and the Mac Program once the result is known.
/// </summary>
public interface INotificationDeviceTest
{
    /// <summary>Seconds between the click and the scheduled notification.</summary>
    const int DelaySeconds = 10;

    /// <summary>
    /// Asks for notification permission and schedules one notification with
    /// sound <see cref="DelaySeconds"/> seconds out. Each step is written
    /// through <paramref name="report"/>, which may be called from any thread
    /// and may still be called after the task ends (for example when the
    /// notification is shown or clicked).
    /// </summary>
    Task RunAsync(Action<string> report);
}
