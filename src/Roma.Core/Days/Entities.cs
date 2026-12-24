namespace Roma.Core.Days;

public enum ItemKind
{
    Routine,
    OneOff,
}

/// <summary>A named section of the daily list, shared by every day.</summary>
public sealed record Section
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required int SortOrder { get; init; }
}

/// <summary>
/// An item that comes back fresh every day from <see cref="StartsOn"/> through <see cref="EndsOn"/>, if set.
/// Stopping it repeating sets <see cref="EndsOn"/>, so past days keep showing it.
/// </summary>
public sealed record RoutineItem
{
    public required Guid Id { get; init; }
    public required Guid SectionId { get; init; }
    public required string Title { get; init; }
    public required int SortOrder { get; init; }
    public TimerSetup? TimerSetup { get; init; }
    public required DateOnly StartsOn { get; init; }
    public DateOnly? EndsOn { get; init; }

    public bool RepeatsOn(DateOnly day) => StartsOn <= day && (EndsOn is null || day <= EndsOn);
}

/// <summary>
/// A routine item's state on one day, made only once the day is touched.
/// Its id is derived from the item and the day, so every computer makes the same row.
/// </summary>
public sealed record RoutineCheck
{
    public required Guid Id { get; init; }
    public required Guid RoutineItemId { get; init; }
    public required DateOnly Day { get; init; }
    public bool IsDone { get; init; }
    public DateTime? DoneAtUtc { get; init; }

    /// <summary>The item was removed from this day only; it still repeats on other days.</summary>
    public bool IsRemoved { get; init; }

    public static Guid IdFor(Guid routineItemId, DateOnly day) => NameBasedGuid.ForRoutineCheck(routineItemId, day);
}

/// <summary>
/// An item for one day. It shows on every day from <see cref="Day"/> until the day it is done,
/// which is what carried over means: no row is copied.
/// </summary>
public sealed record OneOffItem
{
    public required Guid Id { get; init; }
    public required Guid SectionId { get; init; }
    public required string Title { get; init; }
    public required int SortOrder { get; init; }
    public TimerSetup? TimerSetup { get; init; }
    public required DateOnly Day { get; init; }

    /// <summary>The day it was done. A finished timer sets the day it was started on, even when it ended on a later day.</summary>
    public DateOnly? DoneOn { get; init; }

    public bool ShowsOn(DateOnly day) => Day <= day && (DoneOn is null || day <= DoneOn);
}
