using System.Globalization;

namespace Roma.Core.Days;

/// <summary>
/// How a routine item has gone up to one day. Nothing here is stored: it is counted from the routine checks
/// and time entries each time a day's list is asked for.
/// </summary>
/// <param name="DaysDone">
/// The days the item was checked among the last <see cref="Days"/> days: the day asked for and the six before it.
/// A day the item was not on the list (before it was added, or removed from that day only) is a day not done.
/// </param>
/// <param name="WeekSeconds">
/// The focus time logged for the item this week, in seconds: from the first day of the week of the day asked for
/// through that day. See <see cref="Checklist.FirstDayOfWeek"/>.
/// </param>
public sealed record RoutineStreak(int DaysDone, int WeekSeconds)
{
    /// <summary>The number of days the streak looks at.</summary>
    public const int Days = 7;

    /// <summary>
    /// The text shown on a routine item, such as "5 of 7 days, 2h 30m".
    /// The time is left out when none was logged this week: "5 of 7 days".
    /// </summary>
    public string Describe()
    {
        var days = string.Create(CultureInfo.InvariantCulture, $"{DaysDone} of {Days} days");
        return WeekSeconds > 0 ? $"{days}, {FocusTime.Describe(WeekSeconds)}" : days;
    }

    /// <summary>The same in full words for screen readers.</summary>
    public string Say()
    {
        var days = string.Create(CultureInfo.InvariantCulture, $"done {DaysDone} of the last {Days} days");
        return WeekSeconds > 0 ? $"{days}, {FocusTime.Say(WeekSeconds)} this week" : days;
    }
}

/// <summary>One past day in short: how much of its list was done and the focus time logged on it.</summary>
public sealed record DaySummary(DateOnly Day, int DoneCount, int TotalCount, int LoggedSeconds);

/// <summary>How logged focus time is written.</summary>
public static class FocusTime
{
    /// <summary>
    /// Hours and whole minutes, such as "2h 30m", "2h" or "45m". Seconds past the last whole minute are dropped,
    /// except that some time under a minute is "under 1m", so logged time never reads as none.
    /// </summary>
    public static string Describe(int seconds)
    {
        if (seconds is > 0 and < 60)
        {
            return "under 1m";
        }

        var minutes = Math.Max(0, seconds) / 60;
        var (hours, rest) = (minutes / 60, minutes % 60);
        var culture = CultureInfo.InvariantCulture;
        return (hours, rest) switch
        {
            (0, _) => string.Create(culture, $"{rest}m"),
            (_, 0) => string.Create(culture, $"{hours}h"),
            _ => string.Create(culture, $"{hours}h {rest}m"),
        };
    }

    /// <summary>The same time in full words for screen readers, such as "2 hours 30 minutes".</summary>
    public static string Say(int seconds)
    {
        if (seconds is > 0 and < 60)
        {
            return "under 1 minute";
        }

        var minutes = Math.Max(0, seconds) / 60;
        var (hours, rest) = (minutes / 60, minutes % 60);
        var culture = CultureInfo.InvariantCulture;
        var hoursText = string.Create(culture, $"{hours} {(hours == 1 ? "hour" : "hours")}");
        var minutesText = string.Create(culture, $"{rest} {(rest == 1 ? "minute" : "minutes")}");
        return (hours, rest) switch
        {
            (0, _) => minutesText,
            (_, 0) => hoursText,
            _ => $"{hoursText} {minutesText}",
        };
    }
}
