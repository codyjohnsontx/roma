using System.Collections.ObjectModel;
using System.Globalization;
using Roma.App.Days;
using Roma.Core.Days;

namespace Roma.App.History;

/// <summary>
/// The past days view: the days to pick from, newest first and grouped by month, and the picked day's list.
/// Everything here is read from the <see cref="Checklist"/> rules and nothing is changed.
/// </summary>
public sealed class HistoryViewModel : ObservableObject
{
    /// <summary>
    /// The months shown at first, and added each time older days are asked for.
    /// The view makes a row for every day it shows, so this keeps a long history quick to open.
    /// </summary>
    public const int MonthsPerPage = 3;

    private readonly Checklist _checklist;
    private readonly Action _close;
    private List<PastMonth> _allMonths = [];
    private DateOnly? _firstDay;
    private DateOnly _today;
    private PastDayViewModel? _day;

    internal HistoryViewModel(Checklist checklist, Action close)
    {
        _checklist = checklist;
        _close = close;
        Refresh();
    }

    /// <summary>The months that are shown, newest first.</summary>
    public ObservableCollection<PastMonth> Months { get; } = [];

    /// <summary>There is no past day yet.</summary>
    public bool HasNoDays => _allMonths.Count == 0;

    /// <summary>There are months older than the ones shown.</summary>
    public bool HasOlderDays => Months.Count < _allMonths.Count;

    /// <summary>The picked day, or null while the days to pick from are showing.</summary>
    public PastDayViewModel? Day
    {
        get => _day;
        private set
        {
            Set(ref _day, value);
            Changed(nameof(IsShowingDays));
        }
    }

    public bool IsShowingDays => _day is null;

    /// <summary>Shows a past day's list. Does nothing for a day that is not a past day.</summary>
    public void Open(DateOnly day)
    {
        if (_firstDay is { } first && day >= first && day < _today)
        {
            Day = new PastDayViewModel(_checklist.GetDay(day), _today, hasPrevious: day > first, hasNext: day < _today.AddDays(-1));
        }
    }

    /// <summary>Shows the day before the picked day.</summary>
    public void OpenPreviousDay() => Step(-1);

    /// <summary>Shows the day after the picked day.</summary>
    public void OpenNextDay() => Step(+1);

    /// <summary>Goes back to the days to pick from, with the month of the picked day among them.</summary>
    public void BackToDays()
    {
        if (Day is { } day)
        {
            ShowMonthsThrough(day.Day);
            Day = null;
        }
    }

    /// <summary>Shows <see cref="MonthsPerPage"/> more months.</summary>
    public void ShowOlderDays() => ShowMonths(Months.Count + MonthsPerPage);

    /// <summary>Goes back to today's list.</summary>
    public void Close() => _close();

    /// <summary>Reads the past days again, which changes them when a new day has started.</summary>
    internal void Refresh()
    {
        _today = _checklist.Today;
        var culture = CultureInfo.CurrentCulture;
        var days = _checklist.GetPastDays();
        _firstDay = days.Count == 0 ? null : days[^1].Day;
        _allMonths =
        [
            .. days
                .GroupBy(d => (d.Day.Year, d.Day.Month))
                .Select(month => new PastMonth(
                    month.First().Day.ToString("MMMM yyyy", culture),
                    [.. month.Select(d => new PastDayRow(d, _today))])),
        ];
        var shown = Math.Max(Months.Count, MonthsPerPage);
        Months.Clear();
        ShowMonths(shown);
        Changed(nameof(HasNoDays));

        // The picked day stays open while it is still a past day, which it is unless the clock was set back.
        if (Day is { } picked)
        {
            Day = null;
            Open(picked.Day);
        }
    }

    private void Step(int days)
    {
        if (Day is { } day)
        {
            Open(day.Day.AddDays(days));
        }
    }

    private void ShowMonthsThrough(DateOnly day)
    {
        var index = _allMonths.FindIndex(m => m.Days.Any(d => d.Day == day));
        ShowMonths(Math.Max(Months.Count, index + 1));
    }

    private void ShowMonths(int count)
    {
        for (var i = Months.Count; i < Math.Min(count, _allMonths.Count); i++)
        {
            Months.Add(_allMonths[i]);
        }

        Changed(nameof(HasOlderDays));
    }
}

/// <summary>One month of past days, newest first.</summary>
public sealed record PastMonth(string Name, IReadOnlyList<PastDayRow> Days);

/// <summary>One past day in the list to pick from.</summary>
public sealed class PastDayRow
{
    internal PastDayRow(DaySummary day, DateOnly today)
    {
        Day = day.Day;
        DateText = PastDayText.Date(day.Day, today);
        SummaryText = PastDayText.Summary(day.DoneCount, day.TotalCount, day.LoggedSeconds);
        SpokenName = $"{DateText}, {PastDayText.SpokenSummary(day.DoneCount, day.TotalCount, day.LoggedSeconds)}";
    }

    public DateOnly Day { get; }

    /// <summary>The day, such as "Monday, December 21".</summary>
    public string DateText { get; }

    /// <summary>What was done and the time logged, such as "4 of 6 done · 1h 20m logged".</summary>
    public string SummaryText { get; }

    public string SpokenName { get; }
}

internal static class PastDayText
{
    /// <summary>"Monday, December 21", with the year when it is not this year.</summary>
    public static string Date(DateOnly day, DateOnly today) =>
        day.ToString(day.Year == today.Year ? "dddd, MMMM d" : "dddd, MMMM d, yyyy", CultureInfo.CurrentCulture);

    public static string Summary(int done, int total, int loggedSeconds)
    {
        var progress = Progress(done, total);
        return loggedSeconds > 0 ? $"{progress} \u00b7 {FocusTime.Describe(loggedSeconds)} logged" : progress;
    }

    public static string SpokenSummary(int done, int total, int loggedSeconds)
    {
        var progress = Progress(done, total);
        return loggedSeconds > 0 ? $"{progress}, {FocusTime.Say(loggedSeconds)} logged" : progress;
    }

    private static string Progress(int done, int total) => total == 0
        ? "Nothing on the list"
        : string.Create(CultureInfo.CurrentCulture, $"{done} of {total} done");
}
