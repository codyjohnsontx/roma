using Microsoft.Data.Sqlite;
using Roma.Core.Tests;

namespace Roma.Storage.Tests;

/// <summary>A database path in its own temporary folder, removed after the test. Each <see cref="Open"/> is a restart.</summary>
public abstract class TempDatabase : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("roma-storage-tests-").FullName;

    internal TestClock Clock { get; } = TestClock.At(2026, 12, 22);
    protected DateTime UtcNow => Clock.GetUtcNow().UtcDateTime;
    protected string DbPath => Path.Combine(_folder, "roma.db");

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
        GC.SuppressFinalize(this);
    }

    protected RomaDatabase Open() => RomaDatabase.Open(DbPath, Clock);

    /// <summary>Runs SQL on the file without EF Core and returns the first value.</summary>
    protected object? Sql(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
