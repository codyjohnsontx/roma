using System.Globalization;
using Avalonia.Controls;
using Microsoft.Data.Sqlite;
using Roma.App.SignIn;
using Roma.Core.Days;
using Roma.Core.Tests;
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

    /// <summary>Starts the app on the test database. Each call is a restart: the window before it is closed first.</summary>
    internal Screen Start(double? width = null, double? height = null)
    {
        _window?.Close();
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        _window = App.OpenMainWindow(DbPath, Clock, MakeAccount);
        _window.Width = width ?? _window.Width;
        _window.Height = height ?? _window.Height;
        _window.Show();
        var screen = new Screen(_window);
        screen.Settle();
        return screen;
    }

    /// <summary>Puts rows in the database before the app starts, through the same rules the app uses.</summary>
    protected void Seed(Action<Checklist> fill)
    {
        var store = ChecklistStore.Load(RomaDatabase.Open(DbPath, Clock));
        fill(store.Checklist);
        store.Save();
    }

    /// <summary>Today's list as a fresh start reads it from the database file.</summary>
    protected DayList Saved() => SavedChecklist().GetToday();

    protected Checklist SavedChecklist() => ChecklistStore.Load(RomaDatabase.Open(DbPath, Clock)).Checklist;

    /// <summary>The saved rows of a section, as "[x] Title" lines with "(every day)" after routine items.</summary>
    protected IReadOnlyList<string> SavedItems(string section) =>
    [
        .. Saved().Sections.Single(s => s.Name == section).Items
            .Select(i => $"{(i.IsDone ? "[x]" : "[ ]")} {i.Title}{(i.Kind == ItemKind.Routine ? " (every day)" : "")}"),
    ];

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
