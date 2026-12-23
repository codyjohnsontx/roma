using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Storage.Tests;

public class TimerRestartTests : TempDatabase
{
    [Fact]
    public void A_running_timer_goes_on_after_a_restart_and_its_finish_is_saved_once()
    {
        var database = Open();
        var list = new Checklist(Clock);
        var section = list.AddSection("Work");
        var guitar = list.AddRoutineItem(list.Today, section.Id, "Guitar");
        Save(database, [section, guitar]);
        Save(database, new TimerEngine(list, database.DeviceId).Start(ItemKind.Routine, guitar.Id, TimerSetup.Countdown(30), rememberSetup: true).Rows);
        Clock.Advance(TimeSpan.FromMinutes(12));

        var reopened = Open();
        var (engine, stale) = (Load(reopened), Load(reopened));

        Assert.Equal(TimeSpan.FromMinutes(18), engine.TimeLeft);

        Clock.Advance(TimeSpan.FromHours(8));
        Save(reopened, engine.Tick().Rows);
        Save(reopened, stale.Tick().Rows);

        using var context = Open().CreateContext();
        Assert.Equal(1800, context.TimeEntries.Single().Seconds);
        Assert.True(context.RoutineChecks.Single().IsDone);
        Assert.Equal(TimerRunState.Finished, context.TimerRuns.Single().State);
        Assert.Equal(TimerSetup.Countdown(30), context.RoutineItems.Single().TimerSetup);
    }

    private TimerEngine Load(RomaDatabase database)
    {
        using var context = database.CreateContext();
        var list = new Checklist(Clock, [.. context.Sections], [.. context.RoutineItems], [.. context.RoutineChecks], [.. context.OneOffItems]);
        return new TimerEngine(list, database.DeviceId, context.TimerRuns.Single());
    }

    private static void Save(RomaDatabase database, IEnumerable<object> rows)
    {
        using var context = database.CreateContext();
        foreach (var row in rows)
        {
            context.Put(row);
        }

        context.SaveChanges();
    }
}
