using Microsoft.EntityFrameworkCore;
using Roma.App.Sync;
using Roma.Server;
using Roma.Server.Tests;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>Computers that sync through the real server code and Postgres, all in this process.</summary>
public abstract class SyncTest : PostgresDatabase
{
    private readonly List<Computer> _computers = [];

    // Not IDisposable: xunit calls only DisposeAsync on a class that has both.
    public override async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        _computers.ForEach(c => c.Dispose());
        await base.DisposeAsync();
    }

    internal Computer NewComputer()
    {
        var computer = new Computer(Server, Google);
        _computers.Add(computer);
        return computer;
    }

    /// <summary>Opens the app a second time on a computer that is signed in, and waits for its first sync.</summary>
    internal async Task<Computer> SecondCopy(Computer first)
    {
        var copy = new Computer(first);
        // It closes before the first one, which deletes the database.
        _computers.Insert(0, copy);
        await copy.Until(() => copy.Sync.Status == SyncStatus.Synced);
        return copy;
    }

    /// <summary>Two computers of the same person, signed in and synced, with a section "Work". Their clocks show the same time.</summary>
    /// <param name="daysAgo">How far the clocks are behind the server's. It refuses changes from its future, so a test that lets days pass starts before today.</param>
    internal async Task<(Computer Mac, Computer Windows)> TwoComputers(int daysAgo = 0)
    {
        var mac = NewComputer();
        if (daysAgo > 0)
        {
            mac.Clock.Now -= TimeSpan.FromDays(daysAgo);
            mac.Start();
        }

        var windows = NewComputer();
        // Each clock started at the real time, a moment apart. A timer that one of them shows for the other needs them to agree.
        windows.Clock.Now = mac.Clock.Now;
        if (daysAgo > 0)
        {
            windows.Start();
        }

        mac.AddSection("Work");
        await mac.SignIn();
        await windows.SignIn();
        Assert.Equal(["Work 0/0"], windows.Screen.Sections);
        return (mac, windows);
    }

    /// <summary>Syncs until every computer has what the others had, and checks that all of them hold the same rows and show the same list.</summary>
    internal static async Task AllAgree(params Computer[] computers)
    {
        foreach (var computer in computers.Concat(computers))
        {
            await computer.Syncs();
        }

        foreach (var other in computers[1..])
        {
            Assert.Equal(computers[0].Rows(), other.Rows());
            Assert.Equal(computers[0].Screen.Sections, other.Screen.Sections);
            Assert.All(computers[0].Screen.Sections, s =>
            {
                var name = s[..s.LastIndexOf(' ')];
                Assert.Equal(computers[0].Screen.Items(name), other.Screen.Items(name));
            });
        }
    }

    internal Task Sql(FormattableString sql) => Use(context => context.Database.ExecuteSqlAsync(sql, Cancel));

    internal async Task<int> Count<T>()
        where T : class
    {
        var count = 0;
        await Use(async context => count = await context.Set<T>().IgnoreQueryFilters().CountAsync(Cancel));
        return count;
    }
}
