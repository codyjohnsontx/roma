# Roma

Roma is a desktop app for a daily checklist with focus timers, for Mac, Windows and Linux. It is written in C# on .NET 11 with [Avalonia](https://avaloniaui.net/) 12. The plan for the first version is on the [planning map](https://github.com/codyjohnsontx/roma/issues/1).

Today the app shows the day list: today's date and progress, and sections you can add, rename, reorder and collapse. Each section holds items you can add, check and delete. An item added with the "every day" box comes back fresh every day, and any other item stays on the list until it is checked or deleted. Every change is saved as you make it, and the list moves on to the new day at 4:00 AM while the app is open.

Clicking an item's title opens the timer picker: a countdown or focus rounds with breaks, from a preset or your own lengths, which the item can remember. While a timer runs, a bar at the bottom of the window shows the time left, with Pause and Stop. Finishing the timer checks the item off, and stopping early logs the time and leaves it unchecked. The timer is saved, so after Roma is closed and opened again it goes on with the right time left.

**Past days** in the header opens the days before today, newest first. Picking one shows its list read-only: what was checked, and the focus time logged for each item. Each "every day" item in today's list also shows a line such as "5 of 7 days, 2h 30m". The first part is the days it was checked among today and the six days before. The second is its focus time this week, from the first day of the week of your computer's language and region settings through today. Days change at 4:00 AM here too, and a timer's time counts for the day the timer was started on. When an item has no focus time this week the line shows the days alone, such as "5 of 7 days". The line changes as soon as a timer stops or finishes. The timer bar stays at the bottom of the window while the past days are open, and Pause and Stop work from there too.

The app can also sign in to a Roma server with Google, but that part is off until a build is given a [server address](#sign-in).

Running with the window closed, the tray, the menu bar and alerts are not built yet, and neither is sync. Builds are not signed with an Apple or Microsoft developer certificate and are meant for testing.

## Project layout

- `Roma.slnx` holds every project that builds on Linux and Windows. `src/Roma.Mac` is left out because it targets `net11.0-macos` and builds only on macOS; build it by path there.
- `src/Roma.Core`: platform-free code, today the day model and rules in `Days/` (with the history counting: streaks, weekly time and past days) and the timer engine in `Timers/`. No Avalonia or operating system references.
- `src/Roma.Storage`: the local SQLite database, through EF Core, with its migrations.
- `src/Roma.App`: screens shared by every platform, the day list in `Days/` and the past days in `History/`. `Look.axaml` holds the shared colours (light and dark), font sizes, spacing and corners, so start there to change the look. `SignIn/` holds the sign-in and the account menu.
- `src/Roma.Desktop`: the Linux and Windows app.
- `src/Roma.Mac`: the macOS app (Apple silicon, macOS 14 or newer, ad-hoc signed).
- `tests/Roma.Core.Tests`: unit tests for `Roma.Core`, with a fake clock.
- `tests/Roma.Storage.Tests`: storage tests on temporary database files.
- `tests/Roma.App.Tests`: headless screen tests (`Avalonia.Headless.XUnit`) that click and type in the real window on a temporary database, and sign-in tests with a fake server and a fake keyring. One test uses a real gnome-keyring on its own D-Bus, and is skipped where `/usr/bin` lacks `dbus-daemon`, `dbus-send` or `gnome-keyring-daemon`.
- Package versions live in `Directory.Packages.props`. Warnings are errors.

## Building it yourself

Install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). On Linux or Windows:

```bash
dotnet build Roma.slnx
dotnet test Roma.slnx
dotnet run --project src/Roma.Desktop
```

To keep the pictures the screen tests draw, set `ROMA_SCREENSHOTS` to a folder.

The macOS app (`src/Roma.Mac`) targets the `net11.0-macos` framework so that later versions can use Apple's notification and menu bar APIs. It builds only on a Mac, with the `macos` workload and the Xcode version that workload requires. The macOS job in the [Desktop workflow](.github/workflows/desktop.yml) pins a .NET SDK (11.0.101), workload (11.0.101.2) and Xcode (27.3) that work together, so install those versions. Xcode 27.3 needs macOS 26.6 or newer. Then:

```bash
dotnet workload install macos --version 11.0.101.2
dotnet build src/Roma.Mac/Roma.Mac.csproj -c Release
open src/Roma.Mac/bin/Release/net11.0-macos/osx-arm64/Roma.app
```

If your Mac cannot run that Xcode, download the build from CI instead.

## Local data

Roma keeps its data in one SQLite file, `roma.db`, in the per-user app data folder: `~/Library/Application Support/Roma` on a Mac, `%LOCALAPPDATA%\Roma` on Windows and `~/.local/share/Roma` on Linux (`$XDG_DATA_HOME/Roma` if that variable is set). The app applies new migrations when it opens the file. While it opens the file, it locks the empty file `roma.db.lock` beside it, so that two copies of Roma never migrate at once. If it cannot open or migrate the file, it shows the reason and leaves the file in place. Which sections are collapsed is kept in the same file but belongs to this computer only and will not sync.

After changing a stored type, add a migration with the EF Core tool (`dotnet tool install --global dotnet-ef --version 11.0.1`):

```bash
dotnet ef migrations add <Name> --project src/Roma.Storage
```

## Sign-in

Roma is a complete app with nobody signed in. Signing in will let a server sync the list between computers, which is not built yet.

The server's address is the `RomaServerAddress` property in `src/Roma.App/Roma.App.csproj`. It is empty, and while it is empty the app shows no sign-in and makes no network call. To turn sign-in on for every build, CI builds included, put the address there and commit it:

```xml
<RomaServerAddress>https://roma.example.com</RomaServerAddress>
```

To try an address in one build, pass it on the command line: `dotnet run --project src/Roma.Desktop -p:RomaServerAddress=https://roma.example.com`. The address must start with `https://`.

With an address set, the day list has an account button at the top right:

1. **Sign in with Google** opens the system browser at the server and waits up to 5 minutes on `http://127.0.0.1:<any free port>/` for it to come back. The list keeps working meanwhile, and **Cancel** ends the wait. Someone the server does not let in sees that in the browser.
2. The menu shows the email the server gave. The app refreshes the sign-in at each start, because the server ends one that has not been used for 14 days.
3. If the server cannot be reached, the menu says so and the person stays signed in. Only when the server refuses the sign-in does Roma ask for a new one.
4. **Sign out** clears this computer and ends the sign-in on the server. Offline it still clears this computer. If the sign-in can be neither removed here nor ended on the server, the person stays signed in and the menu says so.

The sign-in is kept in the Keychain on a Mac, in the file `sign-in.bin` encrypted with DPAPI on Windows, and in the system keyring (libsecret) on Linux. If that storage cannot be used, Roma keeps the sign-in in memory only, says so in the menu, and needs a new sign-in after each start. Signing in or out then still tries to clear what that storage held. It never writes a plain file. The empty file `sign-in.lock` beside the database keeps two copies of Roma from refreshing at once, and one from saving a refreshed sign-in while the other signs out.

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

## License

[MIT](LICENSE)
