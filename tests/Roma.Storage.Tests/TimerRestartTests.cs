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
        database.Save(new TimerEngine(list, database.DeviceId).Start(ItemKind.Routine, guitar.Id, TimerSetup.Countdown(30), rememberSetup: true));
        Clock.Advance(TimeSpan.FromMinutes(12));

        var reopened = Open();
        var (engine, stale) = (Load(reopened), Load(reopened));

        Assert.Equal(TimeSpan.FromMinutes(18), engine.TimeLeft);

        Clock.Advance(TimeSpan.FromHours(8));
        reopened.Save(engine.Tick());
        reopened.Save(stale.Tick());

        using var context = Open().CreateContext();
        Assert.Equal(1800, context.TimeEntries.Single().Seconds);
        Assert.True(context.RoutineChecks.Single().IsDone);
        Assert.Equal(TimerRunState.Finished, context.TimerRuns.Single().State);
        Assert.Equal(TimerSetup.Countdown(30), context.RoutineItems.Single().TimerSetup);
    }

    [Theory]
    [InlineData("pause", TimerRunState.Paused, 0, false)]
    [InlineData("stop", TimerRunState.Stopped, 720, false)]
    [InlineData("finish", TimerRunState.Finished, 1800, true)]
    public void A_timer_update_is_saved_when_another_writer_changes_its_rows_during_the_save(
        string action, TimerRunState state, int seconds, bool done)
    {
        var database = Open();
        var list = new Checklist(Clock);
        var section = list.AddSection("Work");
        var guitar = list.AddRoutineItem(list.Today, section.Id, "Guitar");
        Save(database, [section, guitar]);
        database.Save(new TimerEngine(list, database.DeviceId).Start(ItemKind.Routine, guitar.Id, TimerSetup.Countdown(30)));
        Clock.Advance(TimeSpan.FromMinutes(action == "finish" ? 30 : 12));
        var (engine, other) = (Load(database), Load(database));
        var racing = new RacingClock(Clock);
        var raced = RomaDatabase.Open(DbPath, racing);

        // The save reads the clock after it has read the stored rows and before it writes them.
        racing.OnNextRead = () => database.Save(Act(other));
        raced.Save(Act(engine));

        Assert.Null(racing.OnNextRead);
        using var context = Open().CreateContext();
        Assert.Equal(state, context.TimerRuns.Single().State);
        Assert.Equal(seconds, context.TimeEntries.ToList().Sum(e => e.Seconds));
        Assert.Equal(done, context.RoutineChecks.ToList().Any(c => c.IsDone));

        TimerUpdate Act(TimerEngine timer) => action switch
        {
            "pause" => timer.Pause(),
            "stop" => timer.Stop(),
            _ => timer.Tick(),
        };
    }

    private sealed class RacingClock(TimeProvider clock) : TimeProvider
    {
        public Action? OnNextRead { get; set; }

        public override TimeZoneInfo LocalTimeZone => clock.LocalTimeZone;

        public override DateTimeOffset GetUtcNow()
        {
            var action = OnNextRead;
            OnNextRead = null;
            action?.Invoke();
            return clock.GetUtcNow();
        }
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
