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
- `src/Roma.Server`: the sync server (ASP.NET Core): sign-in, and the same tables on Postgres with their migrations.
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

The server will sync the app's data between computers. So far it answers `GET /health` and signs people in. There is no sync yet, it is not deployed anywhere, and the app does not use it yet. [Deploying](#deploying) lists the steps to host it.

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

The server uses [OpenIddict](https://documentation.openiddict.com/) and is the only part of Roma that talks to Google. The app will sign in like this:

1. It listens on `http://127.0.0.1:<any free port>/` and opens the browser at `/connect/authorize` with the client id `roma-desktop`, the scopes `openid email offline_access` and an S256 PKCE challenge. No other redirect address is accepted, and there is no client secret.
2. The person picks a Google account. Google must have verified its email. Someone who is not allowed in sees "Roma is not open for sign-up yet", and no account is made.
3. The browser returns to the app with a code, which works once, for 5 minutes. The app exchanges it at `/connect/token` for an access token (1 hour), a refresh token (14 days) and an identity token that holds the email.
4. Each refresh gives a new refresh token and ends the old one. Using an old one again ends that whole sign-in. `/connect/revoke` ends a refresh token at sign-out.

The allow list is checked at each sign-in and at each refresh, so someone taken off it can use the server for at most another hour. To add a person, run this on the database:

```sql
INSERT INTO "AllowedUser" ("Email") VALUES ('friend@example.com');
```

Sign-in works only over HTTPS. Behind a host that handles HTTPS itself, set `PublicHost`. The server then uses `https://<PublicHost>` as its own address for every request, including the callback address it gives Google. It takes no address from the request and reads no `X-Forwarded` header. The host in front has to redirect plain HTTP to HTTPS, as Render does.

### Tests and image

The database tests need a Postgres server. Each test makes its own database there and drops it afterwards, so the user must be allowed to create databases. Without `ROMA_TEST_POSTGRES` those tests are skipped, except in CI, where they fail.

```bash
docker run --rm --detach --name roma-postgres --publish 127.0.0.1:5432:5432 --env POSTGRES_PASSWORD=postgres postgres:18
ROMA_TEST_POSTGRES="Host=localhost;Username=postgres;Password=postgres" dotnet test Roma.Server.slnx
docker stop roma-postgres
```

In the sign-in tests the server runs unchanged and only Google's replies are fake. The fake is part of the test project, and no setting of the server can turn it on.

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

**Check it.** Open `https://<name>.onrender.com/health`, which should show `{"status":"ok"}`. The free server sleeps after 15 minutes without requests, so the first reply can take about a minute. Then open this address in a browser and pick the owner's Google account:

```text
https://<name>.onrender.com/connect/authorize?client_id=roma-desktop&response_type=code&redirect_uri=http://127.0.0.1:49152/&scope=openid%20email&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256
```

Sign-in works if the browser ends at an address that starts with `http://127.0.0.1:49152/?code=`. The page itself does not load, because no app is listening there. If the service does not start, its log in Render names the setting or the database problem.

**Stop deploying.** On Render, first set **Auto Sync** to **No** in the Blueprint's settings, because a sync puts the values in `render.yaml` back. Then turn **Auto-Deploy** off in the service's settings. The last deployed version keeps running. To take the server offline too, suspend the service there. The data stays in Neon.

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
