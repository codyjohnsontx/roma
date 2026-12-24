# Roma

Roma is a desktop app for a daily checklist with focus timers, for Mac, Windows and Linux. It is written in C# on .NET 11 with [Avalonia](https://avaloniaui.net/) 12. The plan for the first version is on the [planning map](https://github.com/codyjohnsontx/roma/issues/1).

Today the app is an empty window titled "Roma". On macOS the window holds a temporary notification device test instead (see below). Builds are not signed with an Apple or Microsoft developer certificate and are meant for testing.

## Project layout

- `Roma.slnx` holds every project that builds on Linux and Windows. `src/Roma.Mac` is left out because it targets `net11.0-macos` and builds only on macOS; build it by path there.
- `src/Roma.Core`: platform-free code, today the day model and rules in `Days/`. No Avalonia or operating system references.
- `src/Roma.App`: screens shared by every platform.
- `src/Roma.Desktop`: the Linux and Windows app.
- `src/Roma.Mac`: the macOS app (Apple silicon, macOS 14 or newer, ad-hoc signed).
- `tests/Roma.Core.Tests`: unit tests for `Roma.Core`, with a fake clock.
- `tests/Roma.App.Tests`: headless screen tests (`Avalonia.Headless.XUnit`).
- `src/Roma.App/DeviceTests` and `src/Roma.Mac/DeviceTests`: the temporary Mac notification device test. To remove it, delete both folders and `tests/Roma.App.Tests/NotificationDeviceTestPanelTests.cs`; delete the `App.NotificationDeviceTest` property and change `new MainWindow(NotificationDeviceTest)` in `App.OnFrameworkInitializationCompleted` back to `new MainWindow()`; delete the `MainWindow` constructor that takes the device test; delete the device test line in the Mac `Program.Main`; and remove the `DeviceTests` `using` lines from `App.axaml.cs`, `MainWindow.axaml.cs` and the Mac `Program.cs`.
- Package versions live in `Directory.Packages.props`. Warnings are errors.

## Building it yourself

Install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). On Linux or Windows:

```bash
dotnet build Roma.slnx
dotnet test Roma.slnx
dotnet run --project src/Roma.Desktop
```

The macOS app (`src/Roma.Mac`) targets the `net11.0-macos` framework so that later versions can use Apple's notification and menu bar APIs. It builds only on a Mac, with the `macos` workload and the Xcode version that workload requires. The macOS job in the [Desktop workflow](.github/workflows/desktop.yml) pins a .NET SDK (11.0.101), workload (11.0.101.2) and Xcode (27.3) that work together, so install those versions. Xcode 27.3 needs macOS 26.6 or newer. Then:

```bash
dotnet workload install macos --version 11.0.101.2
dotnet build src/Roma.Mac/Roma.Mac.csproj -c Release
open src/Roma.Mac/bin/Release/net11.0-macos/osx-arm64/Roma.app
```

If your Mac cannot run that Xcode, download the build from CI instead.

## Downloading a CI build

The [Desktop workflow](.github/workflows/desktop.yml) builds and tests the app on Linux, Windows and macOS for every pull request and every push to `main`, and can also be started by hand from the Actions tab. Each run attaches the Mac, Windows and Linux apps. Downloading them needs a signed-in GitHub account. GitHub keeps them for 90 days.

1. Open the repository's **Actions** tab and choose the **Desktop** workflow.
2. Open a green run and scroll to **Artifacts** at the bottom of the page.
3. Download `Roma-macos-arm64.zip` (Mac with Apple silicon, macOS 14 or newer), `Roma-windows-x64` (64-bit Windows) or `Roma-linux-x64` (64-bit Linux).

**macOS, first open.** The app has an ad-hoc signature, not an Apple Developer ID, so macOS blocks the first open of a downloaded copy. You only need to do this once per download:

1. Double-click the zip to get `Roma.app`. You can move it to Applications.
2. Double-click `Roma.app`. macOS says it could not verify the app. Click **Done**.
3. Open **System Settings > Privacy & Security**, scroll down to **Security**, and click **Open Anyway** next to the Roma message. The button is there for about an hour after the blocked open.
4. Confirm with your password or Touch ID, then click **Open Anyway** in the dialog that follows.

After that, Roma opens with a normal double-click.

**Windows.** Unzip `Roma-windows-x64` and run `Roma.exe`. If SmartScreen warns that it protected your PC, choose **More info**, then **Run anyway**.

**Linux.** Unzip `Roma-linux-x64`, then run `chmod +x Roma` (the download does not keep the executable bit) and `./Roma`.

## Mac notification device test

This temporary test finds out whether the ad-hoc signed Mac build can post real macOS notifications. If it cannot, Roma will play a sound and bring its window forward instead.

1. Download `Roma-macos-arm64.zip` from the pull request's Desktop run and open it as described under "macOS, first open" above.
2. In the Roma window, click **Ask permission and notify in 10 s**.
3. If macOS asks whether Roma may send notifications, click **Allow**.
4. Keep Roma open and wait for the `Notification accepted for delivery.` line under **Result**. It shows the time the notification is due, about 10 seconds later. Watch for a banner with a sound at that time.
5. Click the button again and wait for a new `Notification accepted for delivery.` line. Then quit Roma (Command-Q) before the due time it shows, and watch for the banner again at that time.

The **Result** text in the window lists each step with the time. You can select and copy it.

- `Permission: granted.` and `Notification accepted for delivery.` mean macOS took the notification. It works only if a banner titled "Roma device test" then appears with a sound, both with Roma open and after quitting it.
- `Permission: denied.` means macOS refused or you clicked **Don't Allow**. To ask again, turn Roma's notifications on in **System Settings > Notifications > Roma** and click the button again.
- `Permission request error:` or `Notification not accepted for delivery:` followed by text means macOS returned an error; the text says which.
- `macOS delivered the notification to Roma while it was in front` means the notification fired while Roma was the front app.
- If a step says granted and accepted but no banner appears, check **System Settings > Notifications > Roma** and that Focus or Do Not Disturb is off.

## License

[MIT](LICENSE)
