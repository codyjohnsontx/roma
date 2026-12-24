using System.Globalization;
using Roma.App.Days;
using Roma.Core.Days;

namespace Roma.App.History;

/// <summary>One past day's list, read-only: each item's check state and the time logged for it on that day.</summary>
public sealed class PastDayViewModel
{
    internal PastDayViewModel(DayList list, DateOnly today, bool hasPrevious, bool hasNext)
    {
        Day = list.Day;
        DateText = PastDayText.Date(list.Day, today);
        ProgressText = PastDayText.Summary(list.DoneCount, list.TotalCount, list.LoggedSeconds);
        SpokenProgress = PastDayText.SpokenSummary(list.DoneCount, list.TotalCount, list.LoggedSeconds);
        // A section that had nothing on it that day would be an empty box.
        Sections = [.. list.Sections.Where(s => s.Items.Count > 0).Select(s => new PastSection(s))];
        HasPrevious = hasPrevious;
        HasNext = hasNext;
    }

    public DateOnly Day { get; }

    /// <summary>The day, such as "Monday, December 21".</summary>
    public string DateText { get; }

    /// <summary>What was done and the time logged, such as "4 of 6 done · 1h 20m logged".</summary>
    public string ProgressText { get; }

    public string SpokenProgress { get; }

    public IReadOnlyList<PastSection> Sections { get; }

    /// <summary>Nothing was on the list that day.</summary>
    public bool IsEmpty => Sections.Count == 0;

    /// <summary>There is a past day before this one.</summary>
    public bool HasPrevious { get; }

    /// <summary>There is a past day after this one. Yesterday is the last.</summary>
    public bool HasNext { get; }
}

/// <summary>One section box of a past day.</summary>
public sealed class PastSection
{
    internal PastSection(DaySection section)
    {
        Name = section.Name;
        CountText = string.Create(CultureInfo.CurrentCulture, $"{section.DoneCount}/{section.Items.Count}");
        SpokenName = string.Create(CultureInfo.CurrentCulture, $"{section.Name}, {section.DoneCount} of {section.Items.Count} done");
        Items = [.. section.Items.Select(i => new PastItem(i))];
    }

    public string Name { get; }

    /// <summary>The done count beside the name, such as "1/3".</summary>
    public string CountText { get; }

    public string SpokenName { get; }

    public IReadOnlyList<PastItem> Items { get; }
}

/// <summary>One item row of a past day.</summary>
public sealed class PastItem
{
    internal PastItem(DayItem item)
    {
        Title = item.Title;
        IsDone = item.IsDone;
        IsEveryDay = item.Kind == ItemKind.Routine;
        CarriedText = ItemViewModel.CarriedTag(item.CarriedDays, "carried 1 day");
        TimeText = item.LoggedSeconds > 0 ? FocusTime.Describe(item.LoggedSeconds) : null;
        SpokenTime = item.LoggedSeconds > 0 ? $"{FocusTime.Say(item.LoggedSeconds)} logged" : null;
        string?[] details = [IsEveryDay ? "every day" : null, CarriedText, SpokenTime];
        var text = string.Join(", ", details.Where(t => t is not null));
        DetailsText = text.Length == 0 ? null : text;
    }

    public string Title { get; }
    public bool IsDone { get; }
    public bool IsEveryDay { get; }

    /// <summary>"carried 1 day" or "carried 3 days" for a one-off item on a day after its own, otherwise null.</summary>
    public string? CarriedText { get; }

    /// <summary>The focus time logged for the item on this day, such as "25m", or null when there is none.</summary>
    public string? TimeText { get; }

    /// <summary>The logged time in full words, such as "25 minutes logged", or null when there is none.</summary>
    public string? SpokenTime { get; }

    /// <summary>The tags and the logged time as one phrase for screen readers, or null when there are none.</summary>
    public string? DetailsText { get; }
}
