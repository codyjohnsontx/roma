using Roma.Core.Days;

namespace Roma.Core.Timers;

public enum TimerEventKind
{
    /// <summary>A phase ended and the next one began.</summary>
    PhaseEnded,

    /// <summary>The last phase ended, so the whole timer is done. No <see cref="PhaseEnded"/> is reported for that phase.</summary>
    TimerFinished,
}

/// <summary>Something that happened at <paramref name="AtUtc"/>, which can be well before Roma noticed it.</summary>
public sealed record TimerEvent(TimerEventKind Kind, ItemKind ItemKind, Guid ItemId, TimerPhase Phase, DateTime AtUtc);

/// <summary>
/// What one call to the <see cref="TimerEngine"/> did. Save <paramref name="Rows"/> in order and in one
/// transaction, so a crash keeps all of the call or none of it. A row can be listed twice; the later copy wins.
/// The engine does not report them again, so after a failed save, load the timer and the checklist again and make
/// a new engine from them before trying again.
/// </summary>
public sealed record TimerUpdate(IReadOnlyList<TimerEvent> Events, IReadOnlyList<object> Rows);
