using Microsoft.EntityFrameworkCore;
using Roma.Server;
using Roma.Server.Tests;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>Computers that sync through the real server code and Postgres, all in this process.</summary>
public abstract class SyncTest : PostgresDatabase, IDisposable
{
    private readonly List<Computer> _computers = [];

    void IDisposable.Dispose()
    {
        _computers.ForEach(c => c.Dispose());
        GC.SuppressFinalize(this);
    }

    internal Computer NewComputer()
    {
        var computer = new Computer(Server, Google);
        _computers.Add(computer);
        return computer;
    }

    /// <summary>Two computers of the same person, signed in and synced, with a section "Work".</summary>
    internal async Task<(Computer Mac, Computer Windows)> TwoComputers()
    {
        var mac = NewComputer();
        var windows = NewComputer();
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
