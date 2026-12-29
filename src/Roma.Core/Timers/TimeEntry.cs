using Roma.Core.Days;

namespace Roma.Core.Timers;

/// <summary>
/// The time logged for one focus segment: a countdown, a focus round, or the part before a stop.
/// Entries are only ever added, never changed. The one exception is the day of an entry that no other computer has yet:
/// it moves to today with its item when a clock that was ahead had dated both after today.
/// </summary>
public sealed record TimeEntry
{
    public required Guid Id { get; init; }
    public required Guid ItemId { get; init; }
    public required ItemKind ItemKind { get; init; }

    /// <summary>The day the timer was started on, even when this segment ended on a later day.</summary>
    public required DateOnly Day { get; init; }

    public required DateTime StartedAtUtc { get; init; }
    public required DateTime EndedAtUtc { get; init; }
    public required int Seconds { get; init; }

    /// <summary>The device that logged the time, which is also the row's last writer.</summary>
    public required Guid DeviceId { get; init; }

    public required bool Finished { get; init; }
}
