using Roma.Core.Days;

namespace Roma.Core.Timers;

/// <summary>
/// One phase of a timer. A countdown is one focus phase. Rounds are focus, break, focus and so on,
/// with no break after the last round. <see cref="Round"/> counts from 1; a break belongs to the round before it.
/// </summary>
public sealed record TimerPhase(bool IsFocus, int Round, TimeSpan Length, bool IsLast)
{
    /// <summary>The phase at <paramref name="index"/>, counting from 0: even phases are focus, odd ones are breaks.</summary>
    public static TimerPhase At(TimerSetup setup, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var isFocus = index % 2 == 0;
        var round = index / 2 + 1;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(round, isFocus ? setup.Rounds : setup.Rounds - 1, nameof(index));
        var minutes = isFocus ? setup.FocusMinutes : setup.BreakMinutes;
        return new TimerPhase(isFocus, round, TimeSpan.FromMinutes(minutes), isFocus && round == setup.Rounds);
    }
}
