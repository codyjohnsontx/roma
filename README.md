# Roma

Roma is a desktop app for a daily checklist with focus timers, for Mac, Windows and Linux. It is written in C# on .NET 11 with [Avalonia](https://avaloniaui.net/) 12. The plan for the first version is on the [planning map](https://github.com/codyjohnsontx/roma/issues/1).

Today the app is only an empty window titled "Roma" that creates its local database when it starts. Builds are not signed with an Apple or Microsoft developer certificate and are meant for testing.

## Project layout

- `Roma.slnx` holds every project that builds on Linux and Windows. `src/Roma.Mac` is left out because it targets `net11.0-macos` and builds only on macOS; build it by path there.
- `Roma.Server.slnx` holds the server and the projects it shares with the app, so building the app never builds the server.
- `src/Roma.Core`: platform-free code, today the day model and rules in `Days/` and the timer row types in `Timers/`. No Avalonia or operating system references.
- `src/Roma.Data`: how the synced rows map to tables, through EF Core. The app and the server share it, so it references no database driver.
- `src/Roma.Storage`: the app's local SQLite database, with its migrations.
- `src/Roma.App`: screens shared by every platform.
- `src/Roma.Desktop`: the Linux and Windows app.
- `src/Roma.Mac`: the macOS app (Apple silicon, macOS 14 or newer, ad-hoc signed).
- `src/Roma.Server`: the sync server (ASP.NET Core), with the same tables on Postgres and their migrations.
- `tests/Roma.Core.Tests`: unit tests for `Roma.Core`, with a fake clock.
- `tests/Roma.Storage.Tests`: storage tests on temporary database files.
- `tests/Roma.App.Tests`: headless screen tests (`Avalonia.Headless.XUnit`).
- `tests/Roma.Server.Tests`: server tests, some of them on a real Postgres server.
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

## Local data

Roma keeps its data in one SQLite file, `roma.db`, in the per-user app data folder: `~/Library/Application Support/Roma` on a Mac, `%LOCALAPPDATA%\Roma` on Windows and `~/.local/share/Roma` on Linux (`$XDG_DATA_HOME/Roma` if that variable is set). The app applies new migrations when it opens the file. While it opens the file, it locks the empty file `roma.db.lock` beside it, so that two copies of Roma never migrate at once. If it cannot open or migrate the file, it shows the reason and leaves the file in place.

After changing a stored type, add a migration with the EF Core tool (`dotnet tool install --global dotnet-ef --version 11.0.1`):

```bash
dotnet ef migrations add <Name> --project src/Roma.Storage
```

## Server

The server will sync the app's data between computers. So far it is a skeleton: it answers `GET /health` and nothing else, there is no sign-in or sync, and it is not deployed anywhere. The app does not use it yet.

```bash
dotnet run --project src/Roma.Server --urls http://localhost:5080
curl http://localhost:5080/health
```

The reply is `{"status":"ok"}`, which means only that the server process is running. It does not check the database, and the server starts without one. The connection string goes in the environment variable `ConnectionStrings__Roma`. The server does not create or migrate the database when it starts.

The database tests need a Postgres server. Each test makes its own database there and drops it afterwards, so the user must be allowed to create databases. Without `ROMA_TEST_POSTGRES` those tests are skipped, except in CI, where they fail.

```bash
docker run --rm --detach --name roma-postgres --publish 127.0.0.1:5432:5432 --env POSTGRES_PASSWORD=postgres postgres:18
ROMA_TEST_POSTGRES="Host=localhost;Username=postgres;Password=postgres" dotnet test Roma.Server.slnx
docker stop roma-postgres
```

To build the container image and run it as CI does:

```bash
docker build -t roma-server .
docker run --rm --publish 127.0.0.1:8080:8080 roma-server
```

The image listens on port 8080, runs as a user without root rights and holds no passwords or keys. The [Server workflow](.github/workflows/server.yml) builds it and runs the tests for every pull request and every push to `main`.

A change to a stored type needs a migration for the server too:

```bash
dotnet ef migrations add <Name> --project src/Roma.Server
```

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
