using System.Globalization;
using Roma.Core.Timers;

namespace Roma.Core.Days;

/// <summary>
/// History: logged focus time, the streak of a routine item and the past days.
/// All of it is counted with the same rules as a day's list, so a past day never disagrees with its totals.
/// </summary>
public sealed partial class Checklist
{
    private readonly Dictionary<Guid, TimeEntry> _timeEntries = [];

    // Seconds logged for one item on one day, so a day's list never reads every entry.
    private readonly Dictionary<(ItemKind Kind, Guid ItemId, DateOnly Day), int> _loggedSeconds = [];

    /// <summary>
    /// The day a week starts on, for "this week". It is the first day of the week of the computer's locale
    /// unless it is set.
    /// </summary>
    public DayOfWeek FirstDayOfWeek { get; init; } = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

    public IReadOnlyCollection<TimeEntry> TimeEntries => _timeEntries.Values;

    /// <summary>
    /// Counts a time entry. An entry counts for its own <see cref="TimeEntry.Day"/>, the day its timer was started on,
    /// whatever the clock says now. Adding an entry with an id that is already here replaces it, so it never counts twice.
    /// </summary>
    public void AddTimeEntry(TimeEntry entry)
    {
        if (_timeEntries.TryGetValue(entry.Id, out var before))
        {
            AddLogged(before, -before.Seconds);
        }

        _timeEntries[entry.Id] = entry;
        AddLogged(entry, entry.Seconds);
    }

    /// <summary>The first day of the week that <paramref name="day"/> is in.</summary>
    public DateOnly WeekStart(DateOnly day) => day.AddDays(-((7 + (int)day.DayOfWeek - (int)FirstDayOfWeek) % 7));

    /// <summary>
    /// The days before today, newest first, back to the first day anything was on the list.
    /// Days Roma was not opened are there too: a day's list needs no stored row.
    /// </summary>
    public IReadOnlyList<DaySummary> GetPastDays()
    {
        var days = new List<DaySummary>();
        if (FirstDay() is { } first)
        {
            for (var day = Today.AddDays(-1); day >= first; day = day.AddDays(-1))
            {
                var list = BuildDay(day, withStreaks: false);
                days.Add(new DaySummary(day, list.DoneCount, list.TotalCount, list.LoggedSeconds));
            }
        }

        return days;
    }

    private DateOnly? FirstDay()
    {
        // A routine item that was stopped on the day it started shows on no day.
        var days = _routineItems.Where(i => i.RepeatsOn(i.StartsOn)).Select(i => i.StartsOn)
            .Concat(_oneOffItems.Select(i => i.Day))
            .ToList();
        return days.Count == 0 ? null : days.Min();
    }

    private bool IsRoutineDone(RoutineItem item, DateOnly day) =>
        IsRoutineVisible(item, day) && CheckOn(item.Id, day)?.IsDone == true;

    private int LoggedOn(ItemKind kind, Guid itemId, DateOnly day) => _loggedSeconds.GetValueOrDefault((kind, itemId, day));

    private RoutineStreak StreakOn(RoutineItem item, DateOnly day)
    {
        var daysDone = 0;
        for (var d = day.AddDays(1 - RoutineStreak.Days); d <= day; d = d.AddDays(1))
        {
            if (IsRoutineDone(item, d))
            {
                daysDone++;
            }
        }

        var weekSeconds = 0;
        for (var d = WeekStart(day); d <= day; d = d.AddDays(1))
        {
            // Time counts on the days the item is on the list, the same days a past day shows it.
            if (IsRoutineVisible(item, d))
            {
                weekSeconds += LoggedOn(ItemKind.Routine, item.Id, d);
            }
        }

        return new RoutineStreak(daysDone, weekSeconds);
    }

    private void AddLogged(TimeEntry entry, int seconds)
    {
        var key = (entry.ItemKind, entry.ItemId, entry.Day);
        _loggedSeconds[key] = _loggedSeconds.GetValueOrDefault(key) + seconds;
    }
}
