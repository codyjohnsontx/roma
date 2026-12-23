namespace Roma.App.DeviceTests;

/// <summary>
/// Temporary device test: finds out whether this build can post system
/// notifications. Only the Mac app provides one. Remove the DeviceTests
/// folders, tests/Roma.App.Tests/NotificationDeviceTestPanelTests.cs, the
/// App.NotificationDeviceTest property and its use in MainWindow and the
/// Mac Program once the result is known.
/// </summary>
public interface INotificationDeviceTest
{
    /// <summary>Seconds between scheduling the notification and its due time.</summary>
    const int DelaySeconds = 10;

    /// <summary>
    /// Asks for notification permission and schedules one notification with
    /// sound, due about <see cref="DelaySeconds"/> seconds after the
    /// "Notification accepted for delivery" line. Each step is written
    /// through <paramref name="report"/>, which may be called from any thread
    /// and may still be called after the task ends (for example when the
    /// notification is shown).
    /// </summary>
    Task RunAsync(Action<string> report);
}
