# Roma

Roma is a desktop app for a daily checklist with focus timers, for Mac, Windows and Linux. It is written in C# on .NET 11 with [Avalonia](https://avaloniaui.net/) 12. The plan for the first version is on the [planning map](https://github.com/codyjohnsontx/roma/issues/1).

Today the app shows the day list: today's date and progress, and sections you can add, rename, reorder and collapse. Each section holds items you can add, check and delete. An item added with the "every day" box comes back fresh every day, and any other item stays on the list until it is checked or deleted. Every change is saved as you make it, and the list moves on to the new day at 4:00 AM while the app is open.

Clicking an item's title opens the timer picker: a countdown or focus rounds with breaks, from a preset or your own lengths, which the item can remember. While a timer runs, a bar at the bottom of the window shows the time left, with Pause and Stop. Finishing the timer checks the item off, and stopping early logs the time and leaves it unchecked. The timer is saved, so after Roma is closed and opened again it goes on with the right time left.

**Past days** in the header opens the days before today, newest first. Picking one shows its list read-only: what was checked, and the focus time logged for each item. Each "every day" item in today's list also shows a line such as "5 of 7 days, 2h 30m". The first part is the days it was checked among today and the six days before. The second is its focus time this week, from the first day of the week of your computer's language and region settings through today. Days change at 4:00 AM here too, and a timer's time counts for the day the timer was started on. When an item has no focus time this week the line shows the days alone, such as "5 of 7 days". The line changes as soon as a timer stops or finishes. The timer bar stays at the bottom of the window while the past days are open, and Pause and Stop work from there too.

The app can also sign in to a Roma server with Google and [sync the list](#sync-between-computers) between computers, but that part is off until a build is given a [server address](#sign-in).

Running with the window closed, the tray, the menu bar and alerts are not built yet. Neither is anything that shows another computer's running timer. Builds are not signed with an Apple or Microsoft developer certificate and are meant for testing.

## Project layout

- `Roma.slnx` holds every project that builds on Linux and Windows. `src/Roma.Mac` is left out because it targets `net11.0-macos` and builds only on macOS; build it by path there.
- `Roma.Server.slnx` holds the server, the projects it shares with the app, and the tests that run the app against the server, so building the app never builds the server.
- `src/Roma.Core`: platform-free code, today the day model and rules in `Days/` (with the history counting: streaks, weekly time and past days), the timer engine in `Timers/`, and how synced rows merge in `Sync/`. No Avalonia or operating system references.
- `src/Roma.Data`: how the synced rows map to tables, through EF Core. The app and the server share it, so it references no database driver.
- `src/Roma.Storage`: the app's local SQLite database, with its migrations and the queue of changes to send.
- `src/Roma.App`: screens shared by every platform, the day list in `Days/` and the past days in `History/`. `Look.axaml` holds the shared colours (light and dark), font sizes, spacing and corners, so start there to change the look. `SignIn/` holds the sign-in and the account menu, and `Sync/` holds what syncs the list and shows how that stands.
- `src/Roma.Desktop`: the Linux and Windows app.
- `src/Roma.Mac`: the macOS app (Apple silicon, macOS 14 or newer, ad-hoc signed).
- `src/Roma.Server`: the sync server (ASP.NET Core): sign-in, push and pull, and the same tables on Postgres with their migrations.
- `tests/Roma.Core.Tests`: unit tests for `Roma.Core`, with a fake clock.
- `tests/Roma.Storage.Tests`: storage tests on temporary database files.
- `tests/Roma.App.Tests`: headless screen tests (`Avalonia.Headless.XUnit`) that click and type in the real window on a temporary database, and sign-in tests with a fake server and a fake keyring. One test uses a real gnome-keyring on its own D-Bus, and is skipped where `/usr/bin` lacks `dbus-daemon`, `dbus-send` or `gnome-keyring-daemon`.
- `tests/Roma.Server.Tests`: server tests, some of them on a real Postgres server.
- `tests/Roma.Sync.Tests`: several copies of the app, each in its own window with its own database, clock and connection, that sync through the real server code and Postgres in one process.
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

Roma is a complete app with nobody signed in. Signing in lets a server [sync the list](#sync-between-computers) between computers.

The server's address is the `RomaServerAddress` property in `src/Roma.App/Roma.App.csproj`. It is empty, and while it is empty the app shows no sign-in and makes no network call. To turn sign-in on for every build, CI builds included, put the address there and commit it. [Deploying](#deploying) has the steps from the start.

```xml
<RomaServerAddress>https://roma.example.com</RomaServerAddress>
```

To try an address in one build, pass it on the command line: `dotnet run --project src/Roma.Desktop -p:RomaServerAddress=https://roma.example.com`. The address must start with `https://`.

With an address set, the day list has an account button at the top right:

1. **Sign in with Google** opens the system browser at the server and waits up to 5 minutes on `http://127.0.0.1:<any free port>/` for it to come back. The list keeps working meanwhile, and **Cancel** ends the wait. Someone the server does not let in sees that in the browser.
2. The menu shows the email the server gave. The app refreshes the sign-in at each start, because the server ends one that has not been used for 14 days.
3. The menu shows how sync stands. If the server cannot be reached, it says so and the person stays signed in. Only when the server refuses the sign-in does Roma ask for a new one.
4. **Sign out** clears this computer and ends the sign-in on the server. Offline it still clears this computer. If the sign-in can be neither removed here nor ended on the server, the person stays signed in and the menu says so.

The sign-in is kept in the Keychain on a Mac, in the file `sign-in.bin` encrypted with DPAPI on Windows, and in the system keyring (libsecret) on Linux. If that storage cannot be used, Roma keeps the sign-in in memory only, says so in the menu, and needs a new sign-in after each start. Signing in or out then still tries to clear what that storage held. It never writes a plain file. The empty file `sign-in.lock` beside the database keeps two copies of Roma from refreshing at once, and one from saving a refreshed sign-in while the other signs out.

## Sync between computers

While somebody is signed in, the app keeps the list the same on all of their computers. The list always works from the local database, so nothing on the screen waits for the network. Without a sign-in there is no request and no status.

- **When.** At the start, 3 seconds after a change, every 5 minutes, and when the computer wakes from sleep. One sync runs at a time. It sends what waits and then fetches what is new. When the server cannot be reached, the app tries again after 15 seconds and then more and more slowly, up to every 5 minutes.
- **Changes wait safely.** A row is marked as waiting in the same transaction as the change itself. It stays so until the server has said that it stored that very version of the row, so a lost reply, a restart or another change in between loses nothing.
- **Status.** The account menu shows "Synced 2 min ago", "Syncing", "Waking server", "Offline" or what is wrong, with **Try again** where that helps. "Waking server" means that there has been no answer for 3 seconds: a free host lets the server sleep, and waking it can take a minute. The day list shows a message only when there is something to know or decide.
- **Changes from another computer** appear without closing an open timer picker, moving the keyboard focus or losing typed text. If the item of an open picker is gone, the picker says so.
- **First sign-in.** The list on the computer and the one on the server are joined. Two sections with the same name stay two sections.
- **Another account.** A list belongs to the first account it was synced with. When somebody else signs in on that computer, nothing is synced and nothing is mixed. The day list asks whether to sign out or to add this computer's list to the account that is signed in now.
- **Timers.** Another computer's timer is stored but not shown yet, and this computer never finishes it or logs time for it. When timers were started on two computers, the first to reach the server goes on. The other one is stopped, its time is logged, and the day list says why.

What the app does for each answer of the server is in the [table below](#sync). Reasons go to the .NET trace log, never with the text of an item.

## Server

The server signs people in and syncs the app's data between their computers. It is not deployed anywhere. [Deploying](#deploying) lists the steps to host it and to give the app its address.

It reads its settings from environment variables. If one is missing or cannot be used, the server does not start, and the error names it.

| Variable | Value |
|---|---|
| `ConnectionStrings__Roma` | The Postgres connection string in its .NET form, `Host=...;Database=...;Username=...;Password=...`. |
| `Google__ClientId`, `Google__ClientSecret` | A Google OAuth client of the type "Web application". Its redirect address is the server's own address followed by `/signin-google`. |
| `OwnerEmail` | The owner's Google email. It is put on the allow list each time the database is migrated. |
| `SigningKey` | Signs tokens. Make one with `openssl genrsa 3072 \| openssl base64 -A`. |
| `EncryptionKey` | Encrypts tokens. Make one with `openssl rand -base64 32`. |
| `SignUpMode` | Optional. `AllowList` (the default) lets in only the emails in the `AllowedUser` table. `Open` lets in anyone with a Google account. |
| `PublicHost` | Optional. The host name people reach the server at, without `https://`, when something in front of it handles HTTPS. |
| `MigrateOnStart` | Optional. `true` creates or updates the tables before the server answers. `false` is the default. |

The two keys live in the environment so that they stay the same when the host restarts the server with an empty disk. Changing either one signs everybody out.

`GET /health` replies `{"status":"ok"}`, which means only that the server process is running. It does not check the database and answers while the database is down.

With `MigrateOnStart` set to `true`, copies that start at the same time wait for each other. If the server cannot reach or migrate the database, it writes the reason to its log and stops, and the host has to start it again. Without the setting, migrate the database with `dotnet ef database update --project src/Roma.Server`, with the variables above set.

### Sign-in

The server uses [OpenIddict](https://documentation.openiddict.com/) and is the only part of Roma that talks to Google. The app signs in like this:

1. It listens on `http://127.0.0.1:<any free port>/` and opens the browser at `/connect/authorize` with the client id `roma-desktop`, the scopes `openid email offline_access` and an S256 PKCE challenge. No other redirect address is accepted, and there is no client secret.
2. The person picks a Google account. Google must have verified its email. Someone who is not allowed in sees "Roma is not open for sign-up yet", and no account is made.
3. The browser returns to the app with a code, which works once, for 5 minutes. The app exchanges it at `/connect/token` for an access token (1 hour), a refresh token (14 days) and an identity token that holds the email.
4. Each refresh gives a new refresh token and ends the old one. Using an old one again ends that whole sign-in. `/connect/revoke` ends a refresh token at sign-out.

The allow list is checked at each sign-in, at each refresh and at each sync request, so someone taken off it gets no more data at once. To add a person, run this on the database:

```sql
INSERT INTO "AllowedUser" ("Email") VALUES ('friend@example.com');
```

Sign-in works only over HTTPS. Behind a host that handles HTTPS itself, set `PublicHost`. The server then uses `https://<PublicHost>` as its own address for every request, including the callback address it gives Google. It takes no address from the request and reads no `X-Forwarded` header. The host in front has to redirect plain HTTP to HTTPS, as Render does.

### Sync

Both routes need the access token in an `Authorization: Bearer` header, and give only the rows of the person it belongs to. The message types are in `src/Roma.Core/Sync`, for the app and the server.

- `POST /sync/push` takes `{"deviceId": ..., "rows": [...]}` with at most 500 rows and 1 MiB. It stores all of the rows or none, and replies 204. Sending the same push again changes nothing, so the app can repeat one whose reply never came.
- `GET /sync/pull?since=<version>` replies `{"rows": [...], "serverVersion": ..., "hasMore": ...}` with at most 500 rows stored after that version, deleted ones included. The first pull uses 0, and each later one uses the last `serverVersion`. While `hasMore` is true, pull again. The app's own rows come back too, because another device's change may be merged into them.

`since` belongs to one account id, the `sub` of the token, which the app can read in the identity token. When a sign-in gives another `sub` than before, also because the person's account was made again, the app syncs nothing until the person [adds the list to that account](#sync-between-computers). Then `since` goes back to 0 and the app pushes everything. It cannot wait for `unknown_version`, because the new account may already have reached the old number.

Known limit: the server cannot tell that an older backup of its database was restored. After a restore, every computer must start again from 0 and push everything, or it can miss rows without an error.

A row names its table and id, and has the last change to each field:

```json
{
  "table": "OneOffItem",
  "id": "0198f3a2-6c1b-7d10-9c55-2f1f6d1c8a01",
  "fields": {
    "Title": { "value": "Call the bank", "changedAtUtc": "2026-12-24T09:00:00Z", "deviceId": "6f1c7c1e-7a55-4a53-8d3e-0c6a4a1b2c3d" }
  }
}
```

A field that has been empty since the row was made is left out. A row that the server may not have yet needs all its other fields. A pulled field keeps the time and the device it came with, also when the app sends it on.

How changes come together:

- Each field is merged on its own. The later change wins, and the higher device id breaks a tie. The order in which changes arrive makes no difference.
- A deleted row stays deleted, also when another device edits it later.
- A time entry is only ever added. If its id is already there, the stored one stays as it is.
- Only the device that started a timer sends it. The same goes for the device that logged a time entry.
- One timer runs per account. When two devices each start one offline, the first to reach the server keeps running. A paused timer, or one whose last phase must have ended by now, does not count. When a device stops one timer and starts another, it sends the stopped one first or in the same push.
- A row may point at an item that is missing or deleted.

A refused request changes nothing. The reply is `{"error": ..., "message": ...}`, with `table`, `id` and `field` when it is about one row.

| Status and `error` | Meaning | What the app does |
|---|---|---|
| 401, no body | The access token is missing, has expired or was ended. | Refresh it and try again. If the refresh is refused, ask the person to sign in. |
| 403 `not_allowed` | The account was deleted or taken off the allow list. | Stop syncing, keep the local data and say so. |
| 400 `malformed`, `invalid_value` | The request or a value does not fit. | Do not repeat it. Keep the changes, log the message and show that sync has a problem. |
| 400 `unknown_field` | The server does not know a table or field, so the app is newer than the server. | Keep the changes and try again after the server is updated. |
| 413 `too_large` | More than 500 rows or 1 MiB. | Send the rows in smaller pushes, oldest change first. |
| 409 `clock_ahead` | A change time is more than 5 minutes ahead of the server's clock. | Ask the person to correct the computer's clock, then give the unsent changes the current time, push again and pull from 0. |
| 409 `timer_running` | Another timer is running. | Stop the timer that the push held, unless it has stopped since, as usual, which logs its time. Then push again and pull. |
| 409 `other_device` | A timer or time entry of another device. | Leave that row out. Only its own device sends it. |
| 409 `unknown_version` | `since` is higher than any version of this account, so it does not belong to it. A lower number from another account is not noticed. | Pull from 0, then push everything. |
| No reply, 5xx, or a push answered with a success other than 204 | The server is starting or has a problem, or something in front of it answered. | Keep the changes and send the same push later. |

### Tests and image

The database tests need a Postgres server. Each test makes its own database there and drops it afterwards, so the user must be allowed to create databases. Without `ROMA_TEST_POSTGRES` those tests are skipped, except in CI, where they fail.

```bash
docker run --rm --detach --name roma-postgres --publish 127.0.0.1:5432:5432 --env POSTGRES_PASSWORD=postgres postgres:18
ROMA_TEST_POSTGRES="Host=localhost;Username=postgres;Password=postgres" dotnet test Roma.Server.slnx
docker stop roma-postgres
```

In the sign-in and sync tests, those of the app included, the server runs unchanged and only Google's replies are fake. The fake is part of the test project, and no setting of the server can turn it on.

To build the container image and run it with the variables above in a file named `server.env`, one `NAME=value` on each line:

```bash
docker build -t roma-server .
docker run --rm --publish 127.0.0.1:8080:8080 --env-file server.env roma-server
curl http://127.0.0.1:8080/health
```

The image listens on port 8080, runs as a user without root rights and holds no passwords or keys. The [Server workflow](.github/workflows/server.yml) runs the tests for every pull request and every push to `main`. It also builds the image and starts two copies at once on an empty database, each with 512 MB of memory.

A change to a stored type needs a migration for the server too:

```bash
dotnet ef migrations add <Name> --project src/Roma.Server
```

### Deploying

The server is meant to run on Render from the `Dockerfile` and [`render.yaml`](render.yaml), with its database on Neon. Do these steps in order. Each account is on a free plan and needs no card. If one asks for a card, stop there. Never put a value in the repository.

1. **Neon.** Create an account on the Free plan and a project with Postgres 18. Under **Connect**, turn connection pooling off, choose **.NET** and copy the connection string. It starts with `Host=`.
2. **Google Cloud.** Create a project without a billing account. Set up the OAuth consent screen for **External** users and publish the app, because until then only listed test users can sign in. Create an OAuth client of the type **Web application** and copy its client ID and client secret. Its redirect address comes in step 5.
3. **Keys.** Run each command once. Save both results in a password manager, because new ones sign everybody out.

   ```bash
   openssl genrsa 3072 | openssl base64 -A   # SigningKey
   openssl rand -base64 32                   # EncryptionKey
   ```

4. **Render.** Create an account and a workspace on the free Hobby plan. Then create a **Blueprint** from this repository, check that `roma-server` has the **Free** instance type, and fill in what it asks for:

   | Name | Value |
   |---|---|
   | `ConnectionStrings__Roma` | The connection string from step 1. |
   | `Google__ClientId`, `Google__ClientSecret` | The client from step 2. |
   | `OwnerEmail` | The Google email that may sign in first. |
   | `SigningKey`, `EncryptionKey` | The two keys from step 3. |

   `render.yaml` sets the rest, including `PublicHost`. Render shows the service's address, `https://<name>.onrender.com`.
5. **Google Cloud again.** Add `https://<name>.onrender.com/signin-google` to the client's authorized redirect URIs.

From then on Render deploys each commit on `main` once all its checks pass.

**Check the server.** Open `https://<name>.onrender.com/health`, which should show `{"status":"ok"}`. The free server sleeps after 15 minutes without requests, so the first reply can take about a minute. Then open this address in a browser and pick the owner's Google account:

```text
https://<name>.onrender.com/connect/authorize?client_id=roma-desktop&response_type=code&redirect_uri=http://127.0.0.1:49152/&scope=openid%20email&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256
```

Sign-in works if the browser ends at an address that starts with `http://127.0.0.1:49152/?code=`. The page itself does not load, because no app is listening there. If the service does not start, its log in Render names the setting or the database problem.

**Give the app the address.** Do this once the server works:

1. Set `RomaServerAddress` in `src/Roma.App/Roma.App.csproj` to `https://<name>.onrender.com` and get that change onto `main`. The address is public, so it may be in the repository. Builds made before this have no sign-in.
2. Install the app from the [Desktop workflow](#downloading-a-ci-build)'s run for that commit on each computer.
3. On each one, choose **Sign in with Google** in the account menu at the top right, with the owner's account. The menu should then say "Synced". An item added on one computer appears on the other within about 5 minutes.

**Free hours.** Neon's Free plan runs the smallest database for about 400 hours a month, and Render's runs one server all month. A signed-in app syncs every 5 minutes, which keeps both awake while it is open. If the hours run out, sync stops until the next month. The app keeps working and sends its changes after that.

**Stop deploying.** On Render, first set **Auto Sync** to **No** in the Blueprint's settings, because a sync puts the values in `render.yaml` back. Then turn **Auto-Deploy** off in the service's settings. The last deployed version keeps running. To take the server offline too, suspend the service there. The data stays in Neon, and the app keeps working on each computer without sync.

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
