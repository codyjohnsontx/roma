using Foundation;
using Roma.App.DeviceTests;
using UserNotifications;

namespace Roma.Mac.DeviceTests;

/// <summary>
/// Temporary device test: asks for notification permission through
/// UNUserNotificationCenter and schedules one notification with sound.
/// </summary>
internal sealed class MacNotificationDeviceTest : INotificationDeviceTest
{
    private const string RequestId = "roma-device-test";

    // UNUserNotificationCenter does not keep its delegate alive.
    private CenterDelegate? _delegate;

    public async Task RunAsync(Action<string> report)
    {
        var center = UNUserNotificationCenter.Current;

        // Without a delegate macOS does not show a notification while the
        // app is in front, so the test could look failed when it was not.
        _delegate ??= new CenterDelegate();
        _delegate.Report = report;
        center.Delegate = _delegate;

        var before = await GetSettingsAsync(center);
        report($"Permission before asking: {before.AuthorizationStatus}.");

        var (granted, authError) = await RequestAuthorizationAsync(center);
        if (authError is not null)
        {
            report($"Permission request error: {Describe(authError)}");
        }

        report(granted ? "Permission: granted." : "Permission: denied.");

        var after = await GetSettingsAsync(center);
        report($"Settings now: status {after.AuthorizationStatus}, alerts {after.AlertSetting}, sound {after.SoundSetting}, alert style {after.AlertStyle}.");

        if (!granted)
        {
            report("No notification scheduled because permission was not granted.");
            return;
        }

        var content = new UNMutableNotificationContent
        {
            Title = "Roma device test",
            Body = "If you see this and heard a sound, Mac notifications work.",
            Sound = UNNotificationSound.Default,
        };
        var trigger = UNTimeIntervalNotificationTrigger.CreateTrigger(INotificationDeviceTest.DelaySeconds, false);
        var request = UNNotificationRequest.FromIdentifier(RequestId, content, trigger);

        var addError = await AddRequestAsync(center, request);
        if (addError is not null)
        {
            report($"Notification not accepted for delivery: {Describe(addError)}");
            return;
        }

        report($"Notification accepted for delivery. It is due at {DateTime.Now.AddSeconds(INotificationDeviceTest.DelaySeconds):HH:mm:ss}.");
    }

    private static string Describe(NSError error) =>
        $"{error.LocalizedDescription} (domain {error.Domain}, code {error.Code})";

    private static Task<UNNotificationSettings> GetSettingsAsync(UNUserNotificationCenter center)
    {
        var done = new TaskCompletionSource<UNNotificationSettings>(TaskCreationOptions.RunContinuationsAsynchronously);
        center.GetNotificationSettings(settings => done.TrySetResult(settings));
        return done.Task;
    }

    private static Task<(bool Granted, NSError? Error)> RequestAuthorizationAsync(UNUserNotificationCenter center)
    {
        var done = new TaskCompletionSource<(bool, NSError?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        center.RequestAuthorization(
            UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound,
            (granted, error) => done.TrySetResult((granted, error)));
        return done.Task;
    }

    private static Task<NSError?> AddRequestAsync(UNUserNotificationCenter center, UNNotificationRequest request)
    {
        var done = new TaskCompletionSource<NSError?>(TaskCreationOptions.RunContinuationsAsynchronously);
        center.AddNotificationRequest(request, error => done.TrySetResult(error));
        return done.Task;
    }

    private sealed class CenterDelegate : UNUserNotificationCenterDelegate
    {
        public Action<string>? Report { get; set; }

        // Called when the notification fires while Roma is in front.
        public override void WillPresentNotification(
            UNUserNotificationCenter center,
            UNNotification notification,
            Action<UNNotificationPresentationOptions> completionHandler)
        {
            Report?.Invoke("macOS delivered the notification to Roma while it was in front; asked macOS to show it as a banner with sound.");
            completionHandler(
                UNNotificationPresentationOptions.Banner
                | UNNotificationPresentationOptions.List
                | UNNotificationPresentationOptions.Sound);
        }

        // Called when the notification is clicked.
        public override void DidReceiveNotificationResponse(
            UNUserNotificationCenter center,
            UNNotificationResponse response,
            Action completionHandler)
        {
            Report?.Invoke("The notification was clicked.");
            completionHandler();
        }
    }
}
