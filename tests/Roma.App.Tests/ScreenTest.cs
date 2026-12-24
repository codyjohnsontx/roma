using System.Globalization;
using Avalonia.Controls;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Roma.App.SignIn;
using Roma.Core.Days;
using Roma.Core.Tests;
using Roma.Core.Timers;
using Roma.Storage;

namespace Roma.App.Tests;

/// <summary>
/// A test that runs the app's window on a database in its own temporary folder, never the real app data folder,
/// with a clock the test sets. The clock starts on Tuesday, December 22, 2026 at 9:00 AM.
/// </summary>
public abstract class ScreenTest : IDisposable
{
    protected static readonly DateOnly Dec22 = new(2026, 12, 22);

    private readonly string _folder = Directory.CreateTempSubdirectory("roma-app-tests-").FullName;
    private MainWindow? _window;

    internal TestClock Clock { get; } = TestClock.At(2026, 12, 22);

    /// <summary>Makes the sign-in of the next start. Null, as in a build without a server address, unless a test sets it.</summary>
    protected Func<Window, Account?>? MakeAccount { get; set; }

    protected string DbPath => Path.Combine(_folder, "roma.db");

    public void Dispose()
    {
        _window?.Close();
        Directory.Delete(_folder, recursive: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Starts the app on the test database. Each call is a restart: the window before it is closed first.
    /// The app reads the test's clock unless another one is given.
    /// </summary>
    internal Screen Start(double? width = null, double? height = null, string culture = "en-US", TimeProvider? time = null)
    {
        _window?.Close();
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        _window = App.OpenMainWindow(DbPath, time ?? Clock, MakeAccount);
        _window.Width = width ?? _window.Width;
        _window.Height = height ?? _window.Height;
        _window.Show();
        var screen = new Screen(_window);
        screen.Settle();
        return screen;
    }

    /// <summary>Closes the app, so the clock can move on while it is not running. <see cref="Start"/> opens it again.</summary>
    protected void Quit()
    {
        _window?.Close();
        _window = null;
    }

    /// <summary>Moves the clock on while the app runs and lets the app react, as a second or a night's sleep passing does.</summary>
    internal void Pass(Screen screen, TimeSpan time)
    {
        Clock.Advance(time);
        screen.Settle();
    }

    /// <summary>Puts rows in the database before the app starts, through the same rules the app uses.</summary>
    protected void Seed(Action<Checklist> fill)
    {
        var store = ChecklistStore.Load(RomaDatabase.Open(DbPath, Clock));
        fill(store.Checklist);
        store.Save();
    }

    /// <summary>
    /// Puts focus time for an item in the database before the app starts, as the rows a timer writes.
    /// It is how a test gives a past day its time without running a timer on that day.
    /// </summary>
    protected void SeedTime(ItemKind kind, Guid itemId, DateOnly day, int minutes)
    {
        var database = RomaDatabase.Open(DbPath, Clock);
        using var context = database.CreateContext();
        var started = Clock.GetUtcNow().UtcDateTime;
        context.TimeEntries.Add(new TimeEntry
        {
            Id = Guid.NewGuid(),
            ItemId = itemId,
            ItemKind = kind,
            Day = day,
            StartedAtUtc = started,
            EndedAtUtc = started.AddMinutes(minutes),
            Seconds = minutes * 60,
            DeviceId = database.DeviceId,
            Finished = true,
        });
        context.SaveChanges();
    }

    /// <summary>Sets the clock to a time of day on a date, in the clock's own zone.</summary>
    protected void GoTo(DateOnly day, int hour = 9, int minute = 0) =>
        Clock.Now = new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.FromHours(-6));

    /// <summary>Today's list as a fresh start reads it from the database file.</summary>
    protected DayList Saved() => SavedChecklist().GetToday();

    protected Checklist SavedChecklist() => ChecklistStore.Load(RomaDatabase.Open(DbPath, Clock)).Checklist;

    /// <summary>The saved rows of a section, as "[x] Title" lines with "(every day)" after routine items.</summary>
    protected IReadOnlyList<string> SavedItems(string section) =>
    [
        .. Saved().Sections.Single(s => s.Name == section).Items
            .Select(i => $"{(i.IsDone ? "[x]" : "[ ]")} {i.Title}{(i.Kind == ItemKind.Routine ? " (every day)" : "")}"),
    ];

    /// <summary>Every timer in the database file, oldest first.</summary>
    protected IReadOnlyList<TimerRun> SavedTimers()
    {
        using var context = RomaDatabase.Open(DbPath, Clock).CreateContext();
        return [.. context.TimerRuns.AsNoTracking().AsEnumerable().OrderBy(r => r.StartedAtUtc)];
    }

    /// <summary>The logged focus time in the database file, oldest first, as "Title: seconds", with "(finished)" after a whole phase.</summary>
    protected IReadOnlyList<string> SavedTime()
    {
        using var context = RomaDatabase.Open(DbPath, Clock).CreateContext();
        var titles = context.RoutineItems.AsNoTracking().AsEnumerable().Select(i => (i.Id, i.Title))
            .Concat(context.OneOffItems.IgnoreQueryFilters().AsNoTracking().AsEnumerable().Select(i => (i.Id, i.Title)))
            .ToDictionary(i => i.Id, i => i.Title);
        return
        [
            .. context.TimeEntries.AsNoTracking().AsEnumerable().OrderBy(e => e.EndedAtUtc)
                .Select(e => $"{titles[e.ItemId]}: {e.Seconds}{(e.Finished ? " (finished)" : "")}"),
        ];
    }

    /// <summary>
    /// Makes the database refuse new focus time, so a timer that stops or finishes cannot be saved.
    /// The rows that are there can still be read. <see cref="AllowNewTime"/> ends it.
    /// </summary>
    protected void RefuseNewTime() => Sql("CREATE TRIGGER RefuseNewTime BEFORE INSERT ON TimeEntry BEGIN SELECT RAISE(ABORT, 'refused by the test'); END");

    protected void AllowNewTime() => Sql("DROP TRIGGER RefuseNewTime");

    protected IReadOnlyList<string> SavedSections() => [.. Saved().Sections.Select(s => s.Name)];

    /// <summary>Runs SQL on the database file without EF Core.</summary>
    protected void Sql(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
