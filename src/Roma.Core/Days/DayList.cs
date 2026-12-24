namespace Roma.Core.Days;

/// <summary>What one day's list shows. See <see cref="Checklist"/> for which days can change.</summary>
public sealed record DayList(DateOnly Day, bool IsReadOnly, IReadOnlyList<DaySection> Sections)
{
    public int DoneCount => Sections.Sum(s => s.DoneCount);
    public int TotalCount => Sections.Sum(s => s.Items.Count);

    /// <summary>The focus time logged on this day for the items on its list, in seconds.</summary>
    public int LoggedSeconds => Sections.Sum(s => s.Items.Sum(i => i.LoggedSeconds));
}

public sealed record DaySection(Guid Id, string Name, IReadOnlyList<DayItem> Items)
{
    public int DoneCount => Items.Count(i => i.IsDone);
}

/// <summary>
/// One row of a day's list. <see cref="CarriedDays"/> is how many days a one-off item has been
/// carried past its own day; it is 0 for routine items and for one-off items on their own day.
/// A carried one-off item is done only on the day it was checked; the days it was carried over show it open.
/// </summary>
public sealed record DayItem(ItemKind Kind, Guid Id, string Title, int SortOrder, bool IsDone, TimerSetup? TimerSetup, int CarriedDays)
{
    public bool IsCarriedOver => CarriedDays > 0;

    /// <summary>The focus time logged for the item on this day, in seconds.</summary>
    public int LoggedSeconds { get; init; }

    /// <summary>A routine item's days done and focus time this week, up to this day. Null for a one-off item.</summary>
    public RoutineStreak? Streak { get; init; }
}

public sealed class DayIsReadOnlyException(DateOnly day)
    : InvalidOperationException($"{day:yyyy-MM-dd} is read-only. Only today can be changed.")
{
    public DateOnly Day { get; } = day;
}
