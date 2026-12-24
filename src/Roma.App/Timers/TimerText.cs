using System.Globalization;
using Roma.Core.Days;
using Roma.Core.Timers;

namespace Roma.App.Timers;

/// <summary>The words and digits the timer bar shows.</summary>
public static class TimerText
{
    // A tick that comes a moment early must not show the second before for another whole second.
    private static readonly TimeSpan Early = TimeSpan.FromMilliseconds(10);

    /// <summary>
    /// The time left as "24:59", or "1:05:00" from one hour up. A started second counts as a whole one,
    /// so a 25 minute timer starts at "25:00" and shows "00:01" during its last second.
    /// </summary>
    public static string TimeLeft(TimeSpan left)
    {
        var seconds = Math.Max(0, (long)Math.Ceiling((left - Early).TotalSeconds));
        var (hours, minutes) = (seconds / 3600, seconds / 60 % 60);
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{seconds % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes:00}:{seconds % 60:00}");
    }

    /// <summary>How long until the text of <see cref="TimeLeft"/> changes next, or until the phase ends once it shows "00:00".</summary>
    public static TimeSpan UntilNextSecond(TimeSpan left)
    {
        if (left > TimeSpan.Zero && left < Early)
        {
            return Early;
        }

        var part = TimeSpan.FromTicks(left.Ticks % TimeSpan.TicksPerSecond);
        return part < Early ? part + TimeSpan.FromSeconds(1) : part;
    }

    /// <summary>"Countdown" for a countdown, or "Round 2 of 4, focus" and "Round 2 of 4, break" for rounds.</summary>
    public static string Phase(TimerSetup setup, TimerPhase phase, bool paused)
    {
        var text = setup.Kind == TimerKind.Countdown
            ? "Countdown"
            : string.Create(CultureInfo.CurrentCulture, $"Round {phase.Round} of {setup.Rounds}, {(phase.IsFocus ? "focus" : "break")}");
        return paused ? text + ", paused" : text;
    }
}
