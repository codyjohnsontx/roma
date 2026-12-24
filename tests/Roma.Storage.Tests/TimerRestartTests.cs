using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Storage.Tests;

public class TimerRestartTests : TempDatabase
{
    [Fact]
    public void A_running_timer_goes_on_after_a_restart_and_its_finish_is_saved_once()
    {
        var store = ChecklistStore.Load(Open());
        var list = store.Checklist;
        var guitar = list.AddRoutineItem(list.Today, list.AddSection("Work").Id, "Guitar");
        store.Save();
        store.Save(EngineOf(store).Start(ItemKind.Routine, guitar.Id, TimerSetup.Countdown(30), rememberSetup: true));
        Clock.Advance(TimeSpan.FromMinutes(12));

        var (reopened, second) = (ChecklistStore.Load(Open()), ChecklistStore.Load(Open()));
        var (engine, stale) = (EngineOf(reopened), EngineOf(second));

        Assert.Equal(TimeSpan.FromMinutes(18), engine.TimeLeft);

        Clock.Advance(TimeSpan.FromHours(8));
        reopened.Save(engine.Tick());
        second.Save(stale.Tick());

        using var context = Open().CreateContext();
        Assert.Equal(1800, context.TimeEntries.Single().Seconds);
        Assert.True(context.RoutineChecks.Single().IsDone);
        Assert.Equal(TimerRunState.Finished, context.TimerRuns.Single().State);
        Assert.Equal(TimerSetup.Countdown(30), context.RoutineItems.Single().TimerSetup);
    }

    [Fact]
    public void A_timer_update_that_conflicts_with_another_writer_fails_and_changes_nothing()
    {
        var store = ChecklistStore.Load(Open());
        var list = store.Checklist;
        var guitar = list.AddRoutineItem(list.Today, list.AddSection("Work").Id, "Guitar");
        store.Save();
        store.Save(EngineOf(store).Start(ItemKind.Routine, guitar.Id, TimerSetup.Countdown(30)));
        Clock.Advance(TimeSpan.FromMinutes(12));
        var racing = new RacingClock(Clock);
        var raced = ChecklistStore.Load(RomaDatabase.Open(DbPath, racing));
        var other = ChecklistStore.Load(Open());
        var stop = EngineOf(raced).Stop();

        // The save reads the clock after it has read the stored rows and before it writes them.
        racing.OnNextRead = () => other.Save(EngineOf(other).Pause());
        Assert.Throws<DbUpdateConcurrencyException>(() => raced.Save(stop));

        using (var context = Open().CreateContext())
        {
            Assert.Equal(TimerRunState.Paused, context.TimerRuns.Single().State);
            Assert.Empty(context.TimeEntries);
        }

        var reloaded = raced.Reload();
        reloaded.Save(EngineOf(reloaded).Stop());

        using var after = Open().CreateContext();
        Assert.Equal(TimerRunState.Stopped, after.TimerRuns.Single().State);
        Assert.Equal(720, after.TimeEntries.Single().Seconds);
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

    private static TimerEngine EngineOf(ChecklistStore store) => new(store.Checklist, store.DeviceId, store.LoadTimer());
}
