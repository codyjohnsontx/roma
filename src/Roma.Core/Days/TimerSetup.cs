using System.Globalization;

namespace Roma.Core.Days;

public enum TimerKind
{
    Countdown,
    Rounds,
}

/// <summary>
/// A timer setup an item can remember: one countdown, or focus rounds with breaks.
/// A countdown has no break and one round. Only the data lives here; running it is the timer engine's job.
/// </summary>
public sealed record TimerSetup
{
    public const int MinMinutes = 1;
    public const int MaxMinutes = 600;
    public const int MinRounds = 1;
    public const int MaxRounds = 99;
    public const int DefaultRounds = 4;

    private TimerSetup(TimerKind kind, int focusMinutes, int breakMinutes, int rounds)
    {
        Kind = kind;
        FocusMinutes = focusMinutes;
        BreakMinutes = breakMinutes;
        Rounds = rounds;
    }

    public TimerKind Kind { get; }
    public int FocusMinutes { get; }
    public int BreakMinutes { get; }
    public int Rounds { get; }

    public static TimerSetup Countdown(int minutes)
    {
        CheckMinutes(minutes, nameof(minutes));
        return new TimerSetup(TimerKind.Countdown, minutes, 0, 1);
    }

    public static TimerSetup FocusRounds(int focusMinutes, int breakMinutes, int rounds = DefaultRounds)
    {
        CheckMinutes(focusMinutes, nameof(focusMinutes));
        CheckMinutes(breakMinutes, nameof(breakMinutes));
        ArgumentOutOfRangeException.ThrowIfLessThan(rounds, MinRounds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rounds, MaxRounds);
        return new TimerSetup(TimerKind.Rounds, focusMinutes, breakMinutes, rounds);
    }

    /// <summary>Rebuilds a setup from its stored columns, with the same checks as the factories.</summary>
    public static TimerSetup FromValues(TimerKind kind, int focusMinutes, int breakMinutes, int rounds) => kind switch
    {
        TimerKind.Countdown when breakMinutes == 0 && rounds == 1 => Countdown(focusMinutes),
        TimerKind.Countdown => throw new ArgumentException("A countdown has no break and one round."),
        TimerKind.Rounds => FocusRounds(focusMinutes, breakMinutes, rounds),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The tag shown on an item, such as "30 min" or "4 x 25/5".</summary>
    public string Describe() => Kind == TimerKind.Countdown
        ? string.Create(CultureInfo.InvariantCulture, $"{FocusMinutes} min")
        : string.Create(CultureInfo.InvariantCulture, $"{Rounds} x {FocusMinutes}/{BreakMinutes}");

    private static void CheckMinutes(int minutes, string name)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minutes, MinMinutes, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minutes, MaxMinutes, name);
    }
}

/// <summary>The fixed presets offered by the timer picker in this version.</summary>
public static class TimerPresets
{
    public static IReadOnlyList<TimerSetup> Countdowns { get; } =
        [.. new[] { 15, 25, 30, 45, 60 }.Select(TimerSetup.Countdown)];

    public static IReadOnlyList<TimerSetup> Rounds { get; } =
        [TimerSetup.FocusRounds(25, 5), TimerSetup.FocusRounds(50, 10)];
}
