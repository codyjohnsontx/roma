using System.Globalization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Roma.App;
using Roma.App.SignIn;
using Roma.App.Sync;
using Roma.App.Tests;
using Roma.Core.Days;
using Roma.Core.Tests;
using Roma.Core.Timers;
using Roma.Server.Tests;
using Roma.Storage;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>
/// One of a person's computers: the real app in a window, on its own database, clock, keyring stand-in and connection.
/// The person uses it through its <see cref="Screen"/>.
/// </summary>
internal sealed class Computer : IDisposable
{
    /// <summary>
    /// The time zone of every computer: the one, a whole number of hours from UTC, in which it was between 12:00 and 13:00
    /// when the tests started. The clocks start at the real time, and a day starts at 4:00 AM. In a fixed zone a test
    /// that moves a clock by an hour or two would cross 4:00 AM at some hours of the real day and land on another day.
    /// From noon no test comes near it, whatever the hour it runs at. The local date is the same as the date in UTC.
    /// </summary>
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone(
        "Test-noon", TimeSpan.FromHours(12 - DateTimeOffset.UtcNow.Hour), "Test-noon", "Test-noon");

    private readonly string _folder;
    private readonly FakeTokenStore _keyring;
    private readonly bool _isSecondCopy;
    private readonly WebApplicationFactory<Program> _server;
    private readonly FakeGoogle _google;
    private MainWindow? _window;

    public Computer(WebApplicationFactory<Program> server, FakeGoogle google)
    {
        _folder = Directory.CreateTempSubdirectory("roma-sync-tests-").FullName;
        _keyring = new();
        _server = server;
        _google = google;
        // The server uses the real time, so the clock starts there. It stands still until the test moves it.
        // Whole seconds, because the rows that travel drop what is finer than a microsecond.
        Clock = new TestClock(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()), Zone);
        Start();
    }

    /// <summary>A second open copy of the app on the same computer, with the same database, clock and keyring.</summary>
    public Computer(Computer first)
    {
        _folder = first._folder;
        _keyring = first._keyring;
        _isSecondCopy = true;
        _server = first._server;
        _google = first._google;
        Clock = first.Clock;
        Start();
    }

    public TestClock Clock { get; }
    public Wire Wire { get; private set; } = null!;
    public Screen Screen { get; private set; } = null!;
    public Account Account { get; private set; } = null!;
    public Syncer Sync => Account.Sync!;
    public string DbPath => Path.Combine(_folder, "roma.db");

    /// <summary>The server version the computer has reached.</summary>
    public long Since => ChecklistStore.Load(Database).Sync.GetAccount()!.Since;

    public RomaDatabase Database => RomaDatabase.Open(DbPath, Clock);

    /// <summary>Opens the app. When it is open already, it is closed first, whatever it is doing.</summary>
    public void Start()
    {
        _window?.Close();
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        Wire = new Wire(_server.Server.CreateHandler());
        _window = global::Roma.App.App.OpenMainWindow(DbPath, Clock, _ =>
            Account = new Account(new SignInServer(new Uri("https://localhost/"), Wire), _keyring, Clock, Browse));
        _window.Show();
        Screen = new Screen(_window);
        Screen.Settle();
    }

    public void Quit()
    {
        _window?.Close();
        _window = null;
    }

    public void Dispose()
    {
        Quit();
        if (!_isSecondCopy)
        {
            TempFolder.Delete(_folder);
        }
    }

    /// <summary>Signs in as a person with a Google account and waits for the first sync.</summary>
    public async Task SignIn(string email = TestServer.Owner, string subject = "1001")
    {
        await SignInOnly(email, subject);
        await Syncs();
    }

    /// <summary>Signs in as a person with a Google account. The first sync has only begun, and may fail.</summary>
    public async Task SignInOnly(string email = TestServer.Owner, string subject = "1001")
    {
        _google.Person = FakeGoogle.Someone(email, subject);
        await Account.SignIn();
        Assert.True(Account.IsSignedIn, Account.Message);
    }

    /// <summary>Notices that the server has ended the sign-in, and signs in again.</summary>
    public async Task SignInAgain()
    {
        await TriesToSync();
        Assert.True(Account.IsSignedOut);
        await SignIn();
    }

    /// <summary>Syncs now, and checks that it worked.</summary>
    public async Task Syncs() => Assert.Equal((SyncStatus.Synced, null), (await TriesToSync(), Sync.Detail));

    public async Task<SyncStatus> TriesToSync()
    {
        await Sync.SyncNow();
        Screen.Settle();
        return Sync.Status;
    }

    /// <summary>Moves the clock on while the app runs.</summary>
    public void Pass(TimeSpan time)
    {
        Clock.Advance(time);
        Screen.Settle();
    }

    public async Task Until(Func<bool> done)
    {
        var limit = Task.Delay(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Screen.Settle();
        while (!done())
        {
            Assert.False(limit.IsCompleted, $"Waited too long. {Sync.StatusText}. {string.Join(" | ", Screen.Texts)}");
            await Task.Delay(5, TestContext.Current.CancellationToken);
            Screen.Settle();
        }
    }

    public void AddSection(string name)
    {
        Screen.Type("New section name", name);
        Screen.Click("Add section");
    }

    public void AddItem(string section, string title, bool everyDay = false)
    {
        Screen.Type($"New item in {section}", title);
        if (everyDay)
        {
            Screen.Click<Avalonia.Controls.CheckBox>($"Repeat the new item in {section} every day");
        }

        Screen.Click($"Add item to {section}");
    }

    /// <summary>Deletes a section. One that keeps items needs the other section they move to.</summary>
    public void DeleteSection(string section, string? moveItemsTo = null)
    {
        Screen.Click($"Delete the section {section}");
        Screen.Click(moveItemsTo is null ? $"Yes, delete the section {section}" : $"Move the items of {section} to {moveItemsTo} and delete {section}");
    }

    public void Rename(string section, string name)
    {
        Screen.Click($"Rename {section}");
        Screen.Replace($"New name for {section}", name);
        Screen.Click("Save the name");
    }

    public void Check(string title) => Screen.Click<Avalonia.Controls.CheckBox>(title);

    public void StartTimer(string title, int minutes = 25)
    {
        Screen.Click($"Timer for {title}");
        Screen.Replace("Custom minutes", minutes.ToString(CultureInfo.InvariantCulture));
        Screen.Click($"Start the timer for {title}");
        Assert.NotNull(Screen.TimerBar);
    }

    /// <summary>Starts a timer of focus rounds with breaks.</summary>
    public void StartRounds(string title, int focusMinutes, int breakMinutes, int rounds)
    {
        Screen.Click($"Timer for {title}");
        Screen.Click("Rounds");
        Screen.Replace("Focus minutes", focusMinutes.ToString(CultureInfo.InvariantCulture));
        Screen.Replace("Break minutes", breakMinutes.ToString(CultureInfo.InvariantCulture));
        Screen.Replace("Number of rounds", rounds.ToString(CultureInfo.InvariantCulture));
        Screen.Click($"Start the timer for {title}");
        Assert.NotNull(Screen.TimerBar);
    }

    /// <summary>Every row in the database file as the server would see it, by id, with each field's value, time and device.</summary>
    public SortedDictionary<Guid, string> Rows()
    {
        // A row's own text has times in it, written in the language of the thread, and opening the app sets that
        // language. It is fixed while the rows are read, so that a row reads the same before and after a restart.
        var language = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            return RowsAsText();
        }
        finally
        {
            CultureInfo.CurrentCulture = language;
        }
    }

    private SortedDictionary<Guid, string> RowsAsText()
    {
        using var context = Database.CreateContext();
        var rows = new SortedDictionary<Guid, string>();
        Add(context.Sections, r => r.Id);
        Add(context.RoutineItems, r => r.Id);
        Add(context.RoutineChecks, r => r.Id);
        Add(context.OneOffItems, r => r.Id);
        Add(context.TimerRuns, r => r.Id);
        Add(context.TimeEntries, r => r.Id);
        return rows;

        void Add<T>(DbSet<T> table, Func<T, Guid> id)
            where T : class
        {
            foreach (var row in table.IgnoreQueryFilters())
            {
                var entry = context.Entry(row);
                rows[id(row)] = $"{row} deleted: {entry.Property("IsDeleted").CurrentValue}, version {entry.Property("ServerVersion").CurrentValue}, "
                    + string.Join(", ", ((Dictionary<string, DateTime>)entry.Property("FieldClock").CurrentValue!).OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key} {f.Value:O}"))
                    + string.Join(", ", ((Dictionary<string, Guid>)entry.Property("FieldDevices").CurrentValue!).OrderBy(f => f.Key, StringComparer.Ordinal));
            }
        }
    }

    public IReadOnlyList<TimerRun> Timers()
    {
        using var context = Database.CreateContext();
        return [.. context.TimerRuns.AsEnumerable().OrderBy(r => r.StartedAtUtc)];
    }

    public IReadOnlyList<TimeEntry> TimeEntries()
    {
        using var context = Database.CreateContext();
        return [.. context.TimeEntries.AsEnumerable().OrderBy(r => r.EndedAtUtc)];
    }

    /// <summary>Changes the list as the app's rules do, without the screen.</summary>
    public void Change(Action<Checklist> change)
    {
        var store = ChecklistStore.Load(Database);
        change(store.Checklist);
        store.Save();
    }

    public void Sql(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>The browser of a person who signs in with Google at once.</summary>
    private async Task<bool> Browse(Uri page)
    {
        var cancel = TestContext.Current.CancellationToken;
        var browser = _server.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        var toGoogle = QueryHelpers.ParseQuery((await browser.GetAsync(page, cancel)).Headers.Location!.Query);
        var back = await browser.GetAsync(QueryHelpers.AddQueryString(toGoogle["redirect_uri"]!, new Dictionary<string, string?>
        {
            ["code"] = FakeGoogle.Code,
            ["state"] = toGoogle["state"],
        }), cancel);
        var toApp = await browser.GetAsync(back.Headers.Location, cancel);
        // Like a real browser, it goes on by itself.
        _ = Task.Run(async () =>
        {
            using var http = new HttpClient();
            await http.GetAsync(toApp.Headers.Location, cancel);
        }, cancel);
        return true;
    }
}
