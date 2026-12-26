using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
using Roma.Storage;

namespace Roma.App.Days;

/// <summary>
/// The day list screen: today's date, progress and sections. Every change goes through the
/// <see cref="Checklist"/> rules and is saved at once, so the screen holds no rule of its own.
/// </summary>
public sealed class DayListViewModel : ObservableObject
{
    // The longest the screen goes without asking the clock what day it is. A timer set for 4:00 AM alone
    // would fire late after the computer sleeps or the clock is changed.
    private static readonly TimeSpan LongestDayCheckWait = TimeSpan.FromMinutes(1);

    private ChecklistStore _store;
    private ITimer? _dayTimer;
    private DateOnly _day;
    private DateOnly _readDay;
    private string _dateText = "";
    private string _progressText = "";
    private string _newSectionName = "";
    private string? _saveError;

    public DayListViewModel(ChecklistStore store)
    {
        _store = store;
        Refresh();
        _readDay = _day;
    }

    public ObservableCollection<SectionViewModel> Sections { get; } = [];

    /// <summary>The day the list shows, such as "Tuesday, December 22".</summary>
    public string DateText
    {
        get => _dateText;
        private set => Set(ref _dateText, value);
    }

    /// <summary>"3 of 7 done", or empty while the list has no items.</summary>
    public string ProgressText
    {
        get => _progressText;
        private set => Set(ref _progressText, value);
    }

    public string NewSectionName
    {
        get => _newSectionName;
        set => Set(ref _newSectionName, value);
    }

    /// <summary>Why the last change could not be saved, or null when everything is saved.</summary>
    public string? SaveError
    {
        get => _saveError;
        private set => Set(ref _saveError, value);
    }

    private Checklist Checklist => _store.Checklist;
    private DayClock Clock => Checklist.Clock;

    /// <summary>Adds the typed section at the end of the list.</summary>
    public void AddSection()
    {
        ShowNewDay();
        if (Try(() => Checklist.AddSection(NewSectionName)))
        {
            NewSectionName = "";
        }
    }

    /// <summary>
    /// Shows the new day if one has started. Returns true when it has, so the list on screen changed.
    /// The new day is made from the saved list, because a second copy of Roma may have changed it.
    /// While that list cannot be read, each call tries again.
    /// </summary>
    public bool ShowNewDay()
    {
        var today = Checklist.Today;
        var isNewDay = today != _day;
        if (!isNewDay && today == _readDay)
        {
            return false;
        }

        if (isNewDay)
        {
            foreach (var item in Sections.SelectMany(s => s.Items))
            {
                item.IsAskingDelete = false;
            }
        }

        if (ReadSaved())
        {
            _readDay = today;
        }

        Refresh();
        return isNewDay;
    }

    /// <summary>Starts showing the new day when it begins at 4:00 AM, until <see cref="StopWatchingForNewDay"/>.</summary>
    public void WatchForNewDay()
    {
        if (_dayTimer is null)
        {
            ShowNewDay();
            _dayTimer = Clock.Time.CreateTimer(_ => Dispatcher.UIThread.Post(OnDayTimer), null, NextDayCheck(), Timeout.InfiniteTimeSpan);
        }
    }

    public void StopWatchingForNewDay()
    {
        _dayTimer?.Dispose();
        _dayTimer = null;
    }

    internal void SetCollapsed(SectionViewModel section, bool collapsed)
    {
        Save();
        try
        {
            _store.SetCollapsed(section.Id, collapsed);
        }
        catch (Exception e) when (IsSaveFailure(e))
        {
            SaveError ??= $"Roma could not collapse or expand the section, so it stays as it was. ({Reason(e)})";
        }

        section.IsCollapsed = _store.IsCollapsed(section.Id);
    }

    internal void Move(SectionViewModel section, bool up)
    {
        ShowNewDay();
        Try(() => _ = up ? Checklist.MoveSectionUp(section.Id) : Checklist.MoveSectionDown(section.Id));
    }

    internal void Rename(SectionViewModel section)
    {
        ShowNewDay();
        if (Try(() => Checklist.RenameSection(section.Id, section.RenameText)))
        {
            section.IsRenaming = false;
        }
    }

    internal void AddItem(SectionViewModel section)
    {
        // A new item belongs to the day that is running now, even if the screen had not caught up yet.
        ShowNewDay();
        var added = section.NewItemEveryDay
            ? Try(() => Checklist.AddRoutineItem(_day, section.Id, section.NewItemTitle))
            : Try(() => Checklist.AddOneOffItem(_day, section.Id, section.NewItemTitle));
        if (added)
        {
            section.NewItemTitle = "";
            section.NewItemEveryDay = false;
        }
    }

    internal void SetDone(ItemViewModel item, bool done) =>
        ChangeItem(item, () => Checklist.SetDone(_day, item.Kind, item.Id, done));

    internal void Delete(ItemViewModel item)
    {
        if (item.Kind == ItemKind.Routine)
        {
            item.IsAskingDelete = true;
        }
        else
        {
            ChangeItem(item, () => Checklist.DeleteOneOffItem(_day, item.Id));
        }
    }

    internal void RemoveFromToday(ItemViewModel item) =>
        ChangeItem(item, () => Checklist.RemoveRoutineItemFromDay(_day, item.Id));

    internal void StopRepeating(ItemViewModel item) =>
        ChangeItem(item, () => Checklist.StopRepeating(_day, item.Id));

    /// <summary>
    /// Changes an item on the list. If a new day started since the list was shown, the row that was used
    /// belongs to yesterday, so the new day is shown and the change is not made. It is also not made when
    /// reading the saved list took the row away.
    /// </summary>
    private void ChangeItem(ItemViewModel item, Action change)
    {
        if (!ShowNewDay() && Sections.Any(s => s.Items.Contains(item)))
        {
            Try(change);
        }
    }

    /// <summary>Makes a change, saves it and shows the result. Returns false when the rules refused it.</summary>
    private bool Try(Action change)
    {
        var accepted = true;
        try
        {
            change();
        }
        catch (ArgumentException)
        {
            // A blank name. The text box keeps what was typed.
            accepted = false;
        }

        if (accepted)
        {
            Save();
        }

        Refresh();
        return accepted;
    }

    private void Save()
    {
        try
        {
            _store.Save();
            SaveError = null;
        }
        catch (Exception e) when (IsSaveFailure(e))
        {
            SaveError = $"Roma could not save your last change. It will try again with your next one. ({Reason(e)})";
        }
    }

    private static bool IsSaveFailure(Exception e) => e is DbUpdateException or SqliteException or IOException;

    private static string Reason(Exception e) => (e.InnerException ?? e).Message;

    private void Refresh()
    {
        var list = Checklist.GetToday();
        _day = list.Day;
        DateText = list.Day.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
        ProgressText = list.TotalCount == 0
            ? ""
            : string.Create(CultureInfo.CurrentCulture, $"{list.DoneCount} of {list.TotalCount} done");
        Rows.Reconcile(Sections, list.Sections, (row, section) => row.Id == section.Id, section => new SectionViewModel(this, section.Id), (_, _) => { });
        for (var i = 0; i < Sections.Count; i++)
        {
            Sections[i].Update(list.Sections[i], isFirst: i == 0, isLast: i == Sections.Count - 1, _store.IsCollapsed(Sections[i].Id));
        }
    }

    private void OnDayTimer()
    {
        if (_dayTimer is not null)
        {
            ShowNewDay();
            _dayTimer.Change(NextDayCheck(), Timeout.InfiniteTimeSpan);
        }
    }

    private TimeSpan NextDayCheck()
    {
        var untilNextDay = Clock.UntilNextDay();
        return untilNextDay < LongestDayCheckWait ? untilNextDay : LongestDayCheckWait;
    }

    /// <summary>
    /// Reads the saved list again. A change here that is not saved yet is saved first, and while that fails
    /// the list stays as it is, because the change would be lost. Returns false when the list was not read.
    /// </summary>
    private bool ReadSaved()
    {
        if (_store.HasUnsavedChanges)
        {
            Save();
        }

        if (_store.HasUnsavedChanges)
        {
            return false;
        }

        try
        {
            ReadAgain();
            return true;
        }
        catch (RomaDatabaseException)
        {
            // The list in memory is still right for this copy, and the next change says what is wrong.
            return false;
        }
    }

    /// <exception cref="RomaDatabaseException">The stored rows cannot be read. Nothing here has changed.</exception>
    private void ReadAgain() => _store = _store.Reload();
}
