using Roma.Core.Days;
using Roma.Core.Timers;

namespace Roma.Core.Sync;

/// <summary>
/// The rule for one running timer per account. When two devices each start one while offline, the one that reaches the
/// server first keeps running. The server refuses the other with <see cref="SyncErrors.TimerRunning"/>, and the device
/// that started it stops it, because no other device may write it.
/// </summary>
public static class RunningTimer
{
    /// <summary>Whether the setup has this phase: focus, break, focus and so on, from 0, with no break after the last round.</summary>
    public static bool HasPhase(TimerSetup setup, int index) => index >= 0 && index <= 2 * (setup.Rounds - 1L);

    /// <summary>
    /// Whether a stored timer still counts as running. A paused one does not, and neither does one whose last phase
    /// has ended by now, so a computer that is asleep or lost never keeps the others from starting a timer.
    /// </summary>
    public static bool IsRunning(TimerRun run, DateTime nowUtc)
    {
        if (run.State != TimerRunState.Running)
        {
            return false;
        }

        var focusLeft = Math.Max(0, run.Setup.Rounds - 1L - (run.PhaseIndex / 2));
        var breaksLeft = Math.Max(0, run.Setup.Rounds - 1L - ((run.PhaseIndex + 1L) / 2));
        var minutesAfterThisPhase = (focusLeft * run.Setup.FocusMinutes) + (breaksLeft * run.Setup.BreakMinutes);
        return (nowUtc - run.PhaseEndsAtUtc).TotalMinutes < minutesAfterThisPhase;
    }
}
