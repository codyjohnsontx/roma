using Roma.Core.Days;

namespace Roma.Core.Timers;

/// <summary>
/// What a stored timer shows at a moment, worked out from its saved fields and a clock. Nothing is changed.
/// This is how a computer shows a timer that another one started. Only that one may write it, so the phases
/// that must have ended by now are only counted here: none is saved, logged or checked off.
/// </summary>
/// <param name="Run">The timer as it is stored, which can be some phases behind <paramref name="Phase"/>.</param>
/// <param name="Phase">The phase the timer must be in at that moment.</param>
/// <param name="TimeLeft">The time left in that phase, never more than its length.</param>
public sealed record TimerReading(TimerRun Run, TimerPhase Phase, TimeSpan TimeLeft)
{
    /// <summary>How long a timer is shown after it was paused. The computer it was left on may never be used again.</summary>
    public static readonly TimeSpan PausedShowsFor = TimeSpan.FromHours(24);

    public bool IsPaused => Run.State == TimerRunState.Paused;

    /// <summary>
    /// Reads a stored timer at a moment. Null when there is nothing to show: it was stopped, it finished,
    /// its last phase must have ended by then, it was paused <see cref="PausedShowsFor"/> ago or longer,
    /// or its fields do not fit together.
    /// Until then a paused timer stands still. One without a pause time never gets too old to show.
    /// The clocks of two computers differ, so the moment can be before the phase began. Then the whole phase is left.
    /// </summary>
    public static TimerReading? At(TimerRun run, DateTime nowUtc)
    {
        if (run.State is not (TimerRunState.Running or TimerRunState.Paused) || PhaseAt(run.Setup, run.PhaseIndex) is not { } phase)
        {
            return null;
        }

        if (run.State == TimerRunState.Paused && nowUtc - run.PausedAtUtc >= PausedShowsFor)
        {
            return null;
        }

        // How far the moment is past the end of the phase. Negative while the phase is going.
        var over = (run.State == TimerRunState.Paused ? run.PausedAtUtc ?? nowUtc : nowUtc) - run.PhaseEndsAtUtc;
        if (run.State == TimerRunState.Running && over >= TimeSpan.Zero)
        {
            // Each phase begins when the one before it ends, as in the engine. Whole pairs of a focus phase and
            // a break are skipped at once, so a clock that is years off costs no more than one that is right.
            var pair = TimeSpan.FromMinutes(run.Setup.FocusMinutes + run.Setup.BreakMinutes);
            var pairs = over.Ticks / pair.Ticks;
            var index = run.PhaseIndex + (2 * pairs);
            over -= pairs * pair;
            do
            {
                if (PhaseAt(run.Setup, ++index) is not { } next)
                {
                    return null;
                }

                phase = next;
                over -= phase.Length;
            }
            while (over >= TimeSpan.Zero);
        }

        var left = -over;
        return new TimerReading(run, phase, left < TimeSpan.Zero ? TimeSpan.Zero : left > phase.Length ? phase.Length : left);
    }

    /// <summary>
    /// The one timer to show of several: a running one before a paused one, and of those the one started last.
    /// Null when none of them has anything to show.
    /// </summary>
    public static TimerReading? Latest(IEnumerable<TimerRun> runs, DateTime nowUtc) => runs
        .Select(run => At(run, nowUtc))
        .OfType<TimerReading>()
        .OrderBy(reading => reading.IsPaused)
        .ThenByDescending(reading => reading.Run.StartedAtUtc)
        .FirstOrDefault();

    /// <summary>The phase, or null when the setup has no phase with this number.</summary>
    private static TimerPhase? PhaseAt(TimerSetup setup, long index) =>
        index >= 0 && index <= (2L * setup.Rounds) - 2 && index <= int.MaxValue ? TimerPhase.At(setup, (int)index) : null;
}
