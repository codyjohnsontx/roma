using Roma.Core.Days;

namespace Roma.Core.Timers;

public enum TimerRunState
{
    Running,
    Paused,
    Stopped,
    Finished,
}

/// <summary>
/// The stored state of one timer. Only the device that started it writes it.
/// Only the data lives here; <see cref="TimerEngine"/> runs it.
/// </summary>
public sealed record TimerRun
{
    public required Guid Id { get; init; }
    public required Guid ItemId { get; init; }
    public required ItemKind ItemKind { get; init; }

    /// <summary>The device that started the timer, which is also the row's last writer.</summary>
    public required Guid DeviceId { get; init; }

    public required TimerSetup Setup { get; init; }
    public required DateTime StartedAtUtc { get; init; }
    public required int PhaseIndex { get; init; }
    public required DateTime PhaseEndsAtUtc { get; init; }
    public DateTime? PausedAtUtc { get; init; }

    /// <summary>
    /// The time spent paused in the current phase, without a pause that is still going. It starts again at 0
    /// with each phase, so a phase's start is its end time minus its length and this.
    /// </summary>
    public int PausedTotalSeconds { get; init; }
    public required TimerRunState State { get; init; }
}
