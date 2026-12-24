using Roma.Core.Days;

namespace Roma.Core.Timers;

/// <summary>
/// Runs one timer at a time for the items of a <see cref="Checklist"/>, using that list's clock.
/// The state is a <see cref="TimerRun"/> with absolute end times, so time left never drifts. Every call first
/// catches up on the phases that have ended by now, each at its own stored end time.
/// A timer belongs to the day it was started on: its time and its check go there, even when it ends on a later day.
/// The engine changes the checklist, and counts the time it logs there, but saves nothing and alerts nobody:
/// that is up to the caller, from the returned <see cref="TimerUpdate"/>.
/// </summary>
public sealed class TimerEngine
{
    private readonly Checklist _checklist;
    private readonly Guid _deviceId;

    /// <param name="checklist">The list whose items are timed and checked off.</param>
    /// <param name="deviceId">This computer's device id.</param>
    /// <param name="stored">
    /// This computer's saved timer, to go on with after a restart. Call <see cref="Tick"/> next to catch up.
    /// A stopped or finished one is ignored.
    /// </param>
    public TimerEngine(Checklist checklist, Guid deviceId, TimerRun? stored = null)
    {
        if (stored is not null && stored.DeviceId != deviceId)
        {
            throw new ArgumentException("Only the device that started a timer can run it.", nameof(stored));
        }

        _checklist = checklist;
        _deviceId = deviceId;
        Current = stored is { State: TimerRunState.Running or TimerRunState.Paused } ? stored : null;
    }

    /// <summary>The running or paused timer, or null.</summary>
    public TimerRun? Current { get; private set; }

    /// <summary>The current timer's phase, or null when there is no timer.</summary>
    public TimerPhase? Phase => Current is { } run ? PhaseOf(run) : null;

    /// <summary>The time left in the current phase, computed from its stored end time. Zero when there is no timer.</summary>
    public TimeSpan TimeLeft
    {
        get
        {
            if (Current is not { } run)
            {
                return TimeSpan.Zero;
            }

            var left = run.PhaseEndsAtUtc - (run.PausedAtUtc ?? _checklist.Clock.UtcNow);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>
    /// Starts a timer for an item on today's list. A timer that is still going is stopped first.
    /// Catching up can finish an earlier timer of the same item and so take it off today's list. Then no timer
    /// starts and the setup is not saved, but the update still has rows to save. <see cref="Current"/> tells whether
    /// a timer started: it is null when none did.
    /// </summary>
    /// <param name="itemKind">The kind of item to time.</param>
    /// <param name="itemId">The item to time.</param>
    /// <param name="setup">The timer to run.</param>
    /// <param name="rememberSetup">Also save the setup on the item.</param>
    /// <exception cref="InvalidOperationException">The item is not on today's list. Nothing was changed.</exception>
    public TimerUpdate Start(ItemKind itemKind, Guid itemId, TimerSetup setup, bool rememberSetup = false)
    {
        // Everything that can fail comes before the first change to the current timer.
        var now = _checklist.Clock.UtcNow;
        var today = _checklist.Clock.DayAt(now);
        if (!IsOn(today, itemKind, itemId))
        {
            throw new InvalidOperationException($"Item {itemId} is not on {today:yyyy-MM-dd}.");
        }

        var changes = new Changes();
        CatchUp(now, changes);
        if (!IsOn(today, itemKind, itemId))
        {
            return changes.ToUpdate();
        }

        StopCurrent(now, changes);
        if (rememberSetup)
        {
            changes.Rows.Add(_checklist.SaveTimerSetup(today, itemKind, itemId, setup));
        }

        Current = new TimerRun
        {
            Id = Guid.CreateVersion7(now),
            ItemId = itemId,
            ItemKind = itemKind,
            DeviceId = _deviceId,
            Setup = setup,
            StartedAtUtc = now,
            PhaseIndex = 0,
            PhaseEndsAtUtc = now + TimerPhase.At(setup, 0).Length,
            State = TimerRunState.Running,
        };
        changes.Rows.Add(Current);
        return changes.ToUpdate();
    }

    /// <summary>Catches up on the phases that have ended. Call it every second and after sleep or a restart.</summary>
    public TimerUpdate Tick()
    {
        var changes = new Changes();
        CatchUp(_checklist.Clock.UtcNow, changes);
        return changes.ToUpdate();
    }

    /// <summary>Pauses a running timer. Does nothing more than <see cref="Tick"/> when there is none.</summary>
    public TimerUpdate Pause()
    {
        var changes = new Changes();
        var now = _checklist.Clock.UtcNow;
        CatchUp(now, changes);
        if (Current is { State: TimerRunState.Running } run)
        {
            Current = run with { State = TimerRunState.Paused, PausedAtUtc = now };
            changes.Rows.Add(Current);
        }

        return changes.ToUpdate();
    }

    /// <summary>Goes on with a paused timer, with the time left it had. Does nothing more than <see cref="Tick"/> when there is none.</summary>
    public TimerUpdate Resume()
    {
        var changes = new Changes();
        var now = _checklist.Clock.UtcNow;
        CatchUp(now, changes);
        if (Current is { State: TimerRunState.Paused, PausedAtUtc: { } pausedAt } run)
        {
            // The span is negative when the computer's clock was set back; moving the end by it still keeps the time left.
            var span = now - pausedAt;
            Current = run with
            {
                State = TimerRunState.Running,
                PausedAtUtc = null,
                PausedTotalSeconds = run.PausedTotalSeconds + Math.Max(0, (int)Math.Round(span.TotalSeconds)),
                PhaseEndsAtUtc = run.PhaseEndsAtUtc + span,
            };
            changes.Rows.Add(Current);
        }

        return changes.ToUpdate();
    }

    /// <summary>Stops the timer, logs its focus time so far and leaves its item unchecked.</summary>
    public TimerUpdate Stop()
    {
        var changes = new Changes();
        var now = _checklist.Clock.UtcNow;
        CatchUp(now, changes);
        StopCurrent(now, changes);
        return changes.ToUpdate();
    }

    private bool IsOn(DateOnly day, ItemKind itemKind, Guid itemId) =>
        _checklist.GetDay(day).Sections.SelectMany(s => s.Items).Any(i => i.Kind == itemKind && i.Id == itemId);

    private DateOnly DayOf(TimerRun run) => _checklist.Clock.DayAt(run.StartedAtUtc);

    private static TimerPhase PhaseOf(TimerRun run) => TimerPhase.At(run.Setup, run.PhaseIndex);

    private void CatchUp(DateTime now, Changes changes)
    {
        if (Current is not { State: TimerRunState.Running } run || now < run.PhaseEndsAtUtc)
        {
            return;
        }

        while (run.State == TimerRunState.Running && now >= run.PhaseEndsAtUtc)
        {
            var phase = PhaseOf(run);
            var endedAt = run.PhaseEndsAtUtc;
            if (phase.IsFocus)
            {
                Log(Entry(run, phase, endedAt, phase.Length, finished: true), changes);
            }

            changes.Events.Add(new TimerEvent(
                phase.IsLast ? TimerEventKind.TimerFinished : TimerEventKind.PhaseEnded, run.ItemKind, run.ItemId, phase, endedAt));
            if (phase.IsLast)
            {
                run = run with { State = TimerRunState.Finished };
                if (_checklist.CheckOffFinished(DayOf(run), run.ItemKind, run.ItemId, endedAt) is { } row)
                {
                    changes.Rows.Add(row);
                }
            }
            else
            {
                run = run with
                {
                    PhaseIndex = run.PhaseIndex + 1,
                    PhaseEndsAtUtc = endedAt + TimerPhase.At(run.Setup, run.PhaseIndex + 1).Length,
                    PausedTotalSeconds = 0,
                };
            }
        }

        changes.Rows.Add(run);
        Current = run.State == TimerRunState.Running ? run : null;
    }

    private void StopCurrent(DateTime now, Changes changes)
    {
        if (Current is not { } run)
        {
            return;
        }

        var phase = PhaseOf(run);
        var endedAt = run.PausedAtUtc ?? now;
        var focused = phase.Length - (run.PhaseEndsAtUtc - endedAt);
        if (phase.IsFocus && focused >= TimeSpan.FromSeconds(1))
        {
            Log(Entry(run, phase, endedAt, focused, finished: false), changes);
        }

        changes.Rows.Add(run with { State = TimerRunState.Stopped, PausedAtUtc = null });
        Current = null;
    }

    // The checklist counts the time at once, so the streak line and the past days show it without a restart.
    private void Log(TimeEntry entry, Changes changes)
    {
        _checklist.AddTimeEntry(entry);
        changes.Rows.Add(entry);
    }

    private TimeEntry Entry(TimerRun run, TimerPhase phase, DateTime endedAt, TimeSpan focused, bool finished) => new()
    {
        Id = NameBasedGuid.ForTimeEntry(run.Id, run.PhaseIndex),
        ItemId = run.ItemId,
        ItemKind = run.ItemKind,
        Day = DayOf(run),
        StartedAtUtc = run.PhaseIndex == 0 && run.StartedAtUtc <= endedAt - focused
            ? run.StartedAtUtc
            : run.PhaseEndsAtUtc - phase.Length - TimeSpan.FromSeconds(run.PausedTotalSeconds),
        EndedAtUtc = endedAt,
        Seconds = (int)focused.TotalSeconds,
        DeviceId = _deviceId,
        Finished = finished,
    };

    private sealed class Changes
    {
        public List<TimerEvent> Events { get; } = [];
        public List<object> Rows { get; } = [];

        public TimerUpdate ToUpdate() => new(Events, Rows);
    }
}
