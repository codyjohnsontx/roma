using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Roma.App.History;
using Roma.App.SignIn;
using Roma.App.Sync;
using Roma.App.Timers;
using Roma.Core.Days;
using Roma.Core.Timers;
using Roma.Storage;

namespace Roma.App.Days;

/// <summary>
/// The day list screen: today's date, progress and sections, the timer picker and the timer bar, and the way to the past days.
/// Every change goes through the <see cref="Checklist"/> rules or the <see cref="TimerEngine"/> and is saved at once,
/// so the screen holds no rule of its own.
/// A timer that another of the person's computers runs is only shown, from its stored fields and this computer's clock.
/// It never reaches the engine, so nothing here can pause, stop, finish or log it.
/// </summary>
public sealed class DayListViewModel : ObservableObject, ISyncScreen
{
    // The longest the screen goes without asking the clock what day it is. A timer set for 4:00 AM alone
    // would fire late after the computer sleeps or the clock is changed.
    private static readonly TimeSpan LongestDayCheckWait = TimeSpan.FromMinutes(1);

    private ChecklistStore _store;
    private TimerEngine _engine;
    private OtherTimers _otherTimers;
    private string? _timerSaveFailure;
    private bool _isFollowingClock;
    private ITimer? _dayTimer;
    private ITimer? _secondTimer;
    private (ItemKind Kind, Guid Id)? _timedItem;
    private DateOnly _day;
    private string _dateText = "";
    private string _progressText = "";
    private string _newSectionName = "";
    private string? _saveError;
    private HistoryViewModel? _history;
    private TimerPickerViewModel? _picker;

    /// <exception cref="RomaDatabaseException">The stored timer cannot be read.</exception>
    public DayListViewModel(ChecklistStore store, Account? account = null)
    {
        Account = account;
        _store = store;
        _engine = new TimerEngine(store.Checklist, store.DeviceId, store.LoadTimer());
        _otherTimers = store.LoadOtherTimers();
        Timer = new TimerBarViewModel(this);
        // A timer that ended while Roma was closed is finished here, at its stored end time.
        ChangeTimer(engine => engine.Tick());
        Refresh();
        Account?.Sync?.Screen = this;
        // Another computer's timer shows only while the list's own account is signed in.
        Account?.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Account.State))
            {
                ShowTimer();
            }
        };
    }

    public ObservableCollection<SectionViewModel> Sections { get; } = [];

    /// <summary>The account menu's sign-in, or null when this build has no server to sign in to.</summary>
    public Account? Account { get; }

    /// <summary>The bar that shows the running or paused timer.</summary>
    public TimerBarViewModel Timer { get; }

    /// <summary>The open timer picker, or null when it is closed.</summary>
    public TimerPickerViewModel? Picker
    {
        get => _picker;
        private set => Set(ref _picker, value);
    }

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

    /// <summary>The past days view while it is open. It is null while today's list is showing.</summary>
    public HistoryViewModel? History
    {
        get => _history;
        private set => Set(ref _history, value);
    }

    /// <summary>
    /// The timer of this item is about to leave the bar, because it was stopped or it finished.
    /// It is raised while the bar still shows.
    /// </summary>
    public event Action<ItemKind, Guid>? TimerEnding;

    /// <summary>What sync has stored is about to be shown, so rows can move, come and go.</summary>
    internal event Action? ShowingPulled;

    /// <summary>What sync has stored is showing.</summary>
    internal event Action? ShownPulled;

    private Checklist Checklist => _store.Checklist;
    private DayClock Clock => Checklist.Clock;

    /// <summary>Shows the past days in place of today's list, until the view is closed.</summary>
    public void OpenHistory()
    {
        ShowNewDay();
        ClosePicker();
        History = new HistoryViewModel(() => Checklist, () => History = null);
    }

    /// <summary>Adds the typed section at the end of the list.</summary>
    public void AddSection()
    {
        if (Try(() => Checklist.AddSection(NewSectionName)))
        {
            NewSectionName = "";
        }
    }

    /// <summary>Shows the new day if one has started. Returns true when it has, so the list on screen changed.</summary>
    public bool ShowNewDay()
    {
        if (Checklist.Today == _day)
        {
            return false;
        }

        Refresh();
        return true;
    }

    /// <summary>
    /// Starts following the clock, until <see cref="StopFollowingClock"/>: the new day is shown when it begins
    /// at 4:00 AM, and the timer bar is redrawn each second while a timer runs.
    /// </summary>
    public void FollowClock()
    {
        if (!_isFollowingClock)
        {
            _isFollowingClock = true;
            _dayTimer = Clock.Time.CreateTimer(_ => Dispatcher.UIThread.Post(OnDayTimer), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _secondTimer = Clock.Time.CreateTimer(_ => Dispatcher.UIThread.Post(OnSecond), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            CatchUp();
            _dayTimer.Change(NextDayCheck(), Timeout.InfiniteTimeSpan);
        }
    }

    public void StopFollowingClock()
    {
        _isFollowingClock = false;
        _dayTimer?.Dispose();
        _dayTimer = null;
        _secondTimer?.Dispose();
        _secondTimer = null;
    }

    /// <summary>
    /// Shows what the clock says now: the new day if one has started, and the timer with the phases that have ended
    /// since the last look. Call it when the window comes back, because the computer may have slept.
    /// </summary>
    public void CatchUp()
    {
        ShowNewDay();
        ChangeTimer(engine => engine.Tick());
        Account?.Sync?.CatchUp();
    }

    /// <summary>
    /// Reads the list again after sync has stored changes from other computers. A change here that is not saved yet
    /// is saved first, and while that fails nothing is read again, because it would be lost.
    /// </summary>
    bool ISyncScreen.ShowPulled()
    {
        if (!ReloadIfAhead())
        {
            return false;
        }

        if (_store.HasUnsavedChanges)
        {
            Save();
            if (SaveError is not null)
            {
                return false;
            }
        }

        try
        {
            ReadAgain();
        }
        catch (RomaDatabaseException)
        {
            return false;
        }

        ShowingPulled?.Invoke();
        Refresh(pastDaysChanged: true, isPulled: true);
        ShownPulled?.Invoke();
        return true;
    }

    bool ISyncScreen.StopTimer(Guid id)
    {
        if (!IsRunning())
        {
            return false;
        }

        // The time that has passed is counted first, because the timer may have ended by now.
        ChangeTimer(engine => engine.Tick());
        if (IsRunning())
        {
            ChangeTimer(engine => engine.Stop());
        }

        return !IsRunning();

        bool IsRunning() => _engine.Current is { State: TimerRunState.Running } run && run.Id == id;
    }

    /// <summary>Starts the timer the picker describes and closes the picker. A timer that is still going is stopped first.</summary>
    public void StartTimer()
    {
        // The item's row belongs to yesterday when a new day has started. Showing the new day closes the picker.
        if (Picker is not { Setup: { } setup } picker || ShowNewDay())
        {
            return;
        }

        Picker = null;
        ChangeTimer(engine => engine.Start(picker.ItemKind, picker.ItemId, setup, picker.Remember));
    }

    /// <summary>Closes the timer picker. Nothing is started or saved.</summary>
    public void ClosePicker() => Picker = null;

    public void PauseOrResumeTimer() =>
        ChangeTimer(engine => engine.Current is { State: TimerRunState.Paused } ? engine.Resume() : engine.Pause());

    /// <summary>Stops the timer. Its focus time so far is logged and its item stays unchecked.</summary>
    public void StopTimer() => ChangeTimer(engine => engine.Stop());

    internal void OpenPicker(ItemViewModel item)
    {
        // The row belongs to yesterday when a new day has started, so the new day is shown instead.
        if (!ShowNewDay() && ReloadIfAhead())
        {
            // A timer that has just ended is not one that Start would stop, and it can have taken the item off the list.
            ChangeTimer(engine => engine.Tick());
            if (Sections.Any(section => section.Items.Contains(item)))
            {
                Picker = new TimerPickerViewModel(this, item);
                ShowTimer();
            }
        }
    }

    internal void SetCollapsed(SectionViewModel section, bool collapsed)
    {
        if (!ReloadIfAhead())
        {
            return;
        }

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

    internal void Move(SectionViewModel section, bool up) =>
        Try(() => _ = up ? Checklist.MoveSectionUp(section.Id) : Checklist.MoveSectionDown(section.Id));

    internal void Rename(SectionViewModel section)
    {
        if (Try(() => Checklist.RenameSection(section.Id, section.RenameText)))
        {
            section.IsRenaming = false;
        }
    }

    /// <summary>
    /// Deletes a section, or for the items without a section only moves them. The items it keeps go to the other
    /// section in the same save, and none is given only when it keeps no items. A timer on one of the items goes on.
    /// </summary>
    internal void DeleteSection(SectionViewModel section, Guid? moveItemsTo) =>
        Try(() => Checklist.DeleteSection(section.Id, moveItemsTo));

    /// <summary>Deletes a section and gives its items to a new one with the name typed in the question, in one save.</summary>
    internal void ReplaceSection(SectionViewModel section) =>
        Try(() => Checklist.ReplaceSection(section.Id, section.ReplacementName));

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
        ChangeItem(() => Checklist.SetDone(_day, item.Kind, item.Id, done));

    internal void Delete(ItemViewModel item)
    {
        if (item.Kind == ItemKind.Routine)
        {
            item.IsAskingDelete = true;
        }
        else
        {
            RemoveItem(item, () => Checklist.DeleteOneOffItem(_day, item.Id));
        }
    }

    internal void RemoveFromToday(ItemViewModel item) =>
        RemoveItem(item, () => Checklist.RemoveRoutineItemFromDay(_day, item.Id));

    internal void StopRepeating(ItemViewModel item) =>
        RemoveItem(item, () => Checklist.StopRepeating(_day, item.Id));

    /// <summary>
    /// Takes an item off the list. Its timer is stopped first, which logs the focus time so far.
    /// The item stays when the stop cannot be saved.
    /// </summary>
    private void RemoveItem(ItemViewModel item, Action remove)
    {
        if (ShowNewDay() || !ReloadIfAhead())
        {
            return;
        }

        if (IsTimed(item))
        {
            ChangeTimer(engine => engine.Stop());
        }

        if (ReloadIfAhead() && !IsTimed(item))
        {
            Try(remove);
        }
    }

    /// <summary>
    /// Changes an item on the list. If a new day started since the list was shown, the row that was used
    /// belongs to yesterday, so the new day is shown and the change is not made.
    /// </summary>
    private void ChangeItem(Action change)
    {
        if (!ShowNewDay())
        {
            Try(change);
        }
    }

    /// <summary>Makes a change, saves it and shows the result. Returns false when the rules refused it.</summary>
    private bool Try(Action change)
    {
        if (!ReloadIfAhead())
        {
            return false;
        }

        var accepted = true;
        try
        {
            change();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            // A blank name, and then the text box keeps what was typed, or a row that has left the list.
            accepted = false;
        }

        if (accepted)
        {
            Save();
            Account?.Sync?.OnLocalChange();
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

    /// <summary>
    /// Asks the timer engine for a change, saves what it did and shows the result.
    /// A call that changed nothing, as most ticks do, writes nothing and only redraws the timer bar.
    /// </summary>
    private void ChangeTimer(Func<TimerEngine, TimerUpdate> change)
    {
        if (!ReloadIfAhead())
        {
            ShowTimer();
            return;
        }

        TimerUpdate update;
        try
        {
            update = change(_engine);
        }
        catch (InvalidOperationException)
        {
            // The engine refuses to start a timer for an item that has left today's list, and then it changed nothing.
            Refresh();
            return;
        }

        if (update.Rows.Count == 0)
        {
            ShowTimer();
            return;
        }

        SaveTimer(update);
        // Time for an earlier day comes from a timer that was started on it and ran past 4:00 AM.
        var today = Checklist.Today;
        Refresh(pastDaysChanged: update.Rows.OfType<TimeEntry>().Any(entry => entry.Day != today));
    }

    private void SaveTimer(TimerUpdate update)
    {
        try
        {
            _store.Save(update);
            SaveError = null;
            Account?.Sync?.OnLocalChange();
        }
        catch (Exception e) when (IsSaveFailure(e) || e is InvalidOperationException)
        {
            // The database refuses with InvalidOperationException to change time that is already logged, which
            // a second open copy of Roma can have done. Whatever the reason, the engine does not report these rows
            // again, so the list and the timer are read again as they were saved.
            _timerSaveFailure = Reason(e);
            ReloadIfAhead();
        }
    }

    /// <summary>
    /// After a timer save fails, the list and the timer here are ahead of the database. This reads them again,
    /// shows them and says why, and every change calls it first. Returns false while they cannot be read,
    /// and then nothing may change.
    /// </summary>
    private bool ReloadIfAhead()
    {
        if (_timerSaveFailure is not null)
        {
            try
            {
                ReadAgain();
                SaveError = $"Roma could not save the timer, so the list and the timer are shown as they were last saved. ({_timerSaveFailure})";
                _timerSaveFailure = null;
                Refresh(pastDaysChanged: true);
            }
            catch (RomaDatabaseException e)
            {
                SaveError = $"Roma could not save the timer or read what is saved, so nothing can be changed for now. ({Reason(e)})";
            }
        }

        return _timerSaveFailure is null;
    }

    /// <exception cref="RomaDatabaseException">The stored rows cannot be read. Nothing here has changed.</exception>
    private void ReadAgain()
    {
        var store = _store.Reload();
        var engine = new TimerEngine(store.Checklist, store.DeviceId, store.LoadTimer());
        _otherTimers = store.LoadOtherTimers();
        _engine = engine;
        _store = store;
    }

    private static bool IsSaveFailure(Exception e) => e is DbUpdateException or SqliteException or IOException;

    private static string Reason(Exception e) => (e.InnerException ?? e).Message;

    /// <summary>Shows today's list and the timer as they are now.</summary>
    /// <param name="pastDaysChanged">Something a past day shows has changed too, so the open past days are read again.</param>
    /// <param name="isPulled">The change came from another computer, so it must not close what the person has open.</param>
    private void Refresh(bool pastDaysChanged = false, bool isPulled = false)
    {
        var list = Checklist.GetToday();
        var isNewDay = list.Day != _day;
        if (isNewDay)
        {
            // The picker and the delete questions were opened from rows of the day that is over.
            Picker = null;
            foreach (var item in Sections.SelectMany(s => s.Items))
            {
                item.IsAskingDelete = false;
            }
        }

        _day = list.Day;
        DateText = list.Day.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
        ProgressText = list.TotalCount == 0
            ? ""
            : string.Create(CultureInfo.CurrentCulture, $"{list.DoneCount} of {list.TotalCount} done");
        Rows.Reconcile(Sections, list.Sections, (row, section) => row.Id == section.Id, section => new SectionViewModel(this, section.Id), (_, _) => { });
        // The boxes of the items whose section is not there are no sections: they are not counted in the order, and nothing moves into them.
        var real = list.Sections.Where(s => s.Id != Checklist.NoSection && s.Id != Checklist.SectionNotArrived).ToList();
        for (var i = 0; i < Sections.Count; i++)
        {
            var id = Sections[i].Id;
            Sections[i].Update(
                list.Sections[i],
                isFirst: real.Count == 0 || id == real[0].Id,
                isLast: real.Count == 0 || id == real[^1].Id,
                _store.IsCollapsed(id),
                Checklist.CountItems(id),
                [.. real.Where(s => s.Id != id)]);
        }

        if (Picker is { } picker)
        {
            // A timer that was started on an earlier day can finish its item and so take it off today's list.
            // An item that another computer took off leaves the picker open, to say so.
            var row = Sections.SelectMany(s => s.Items).FirstOrDefault(i => i.Kind == picker.ItemKind && i.Id == picker.ItemId);
            picker.IsGone = row is null && (isPulled || picker.IsGone);
            picker.IsWaiting = row is { CanChange: false };
            if (row is null && !picker.IsGone)
            {
                Picker = null;
            }
        }

        ShowTimer();
        // The open past days are read again only when they have changed: yesterday has just become one of them,
        // or a timer logged time for one. Their rows stay as they are when a timer of today stops or finishes.
        if (isNewDay || pastDaysChanged)
        {
            History?.Refresh();
        }
    }

    /// <summary>
    /// Shows the engine's timer in the bar, on its item's row and in the open picker, and sets the next tick.
    /// Without one, the bar shows the timer that another computer runs, if there is one. The picker warns of that one either way.
    /// </summary>
    private void ShowTimer()
    {
        var run = _engine.Current;
        if (run is null && _timedItem is var (kind, id))
        {
            TimerEnding?.Invoke(kind, id);
        }

        _timedItem = run is null ? null : (run.ItemKind, run.ItemId);
        var elsewhere = ElsewhereTimer();
        if (run is not null)
        {
            Timer.Show(TitleOf(run) ?? "An item that is no longer on the list", run.Setup, _engine.Phase!, _engine.TimeLeft, run.State == TimerRunState.Paused);
        }
        else if (elsewhere is not null)
        {
            // Its item can be deleted here, or not have arrived yet.
            Timer.Show(TitleOf(elsewhere.Run) ?? "An item that is not on this list", elsewhere.Run.Setup, elsewhere.Phase, elsewhere.TimeLeft, elsewhere.IsPaused, isElsewhere: true);
        }
        else
        {
            Timer.Hide();
        }

        foreach (var item in Sections.SelectMany(s => s.Items))
        {
            item.IsTimed = IsTimed(item);
        }

        if (Picker is { } picker)
        {
            var stops = run is null
                ? null
                : run.ItemKind == picker.ItemKind && run.ItemId == picker.ItemId
                    ? "This item's timer is still going. Starting stops it, logs its focus time so far and starts again."
                    : $"Starting stops the timer for \u201c{TitleOf(run) ?? "another item"}\u201d. Its focus time so far is logged and it stays unchecked.";
            // A paused timer does not keep another computer from running one.
            var warning = elsewhere is { IsPaused: false }
                ? "A timer is running on another of your computers. If it is still going when Roma next syncs, a timer you start here is stopped and its focus time is logged."
                : null;
            picker.StopsText = picker.IsGone || picker.IsWaiting || (stops ?? warning) is null
                ? null
                : string.Join(" ", new[] { stops, warning }.OfType<string>());
        }

        // Only a running timer counts down. A paused one stays as it is until Resume, or until a sync says that it goes on elsewhere.
        var counting = run is { State: TimerRunState.Running } ? _engine.TimeLeft : elsewhere is { IsPaused: false } ? elsewhere.TimeLeft : (TimeSpan?)null;
        _secondTimer?.Change(
            _isFollowingClock && counting is { } left ? TimerText.UntilNextSecond(left) : Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// The timer that another of the person's computers runs, as it must stand now by this computer's clock, or null.
    /// It is read from the rows that sync stored, so it goes away by itself when its last phase must have ended.
    /// Unless the account that the list belongs to is signed in, those rows can no longer change, so nothing is shown.
    /// </summary>
    private TimerReading? ElsewhereTimer() =>
        Account?.AccountId is { } id && id == _otherTimers.AccountId ? TimerReading.Latest(_otherTimers.Runs, Clock.UtcNow) : null;

    private bool IsTimed(ItemViewModel item) => _engine.Current is { } run && run.ItemKind == item.Kind && run.ItemId == item.Id;

    private string? TitleOf(TimerRun run) => run.ItemKind == ItemKind.Routine
        ? Checklist.RoutineItems.FirstOrDefault(i => i.Id == run.ItemId)?.Title
        : Checklist.OneOffItems.FirstOrDefault(i => i.Id == run.ItemId)?.Title;

    private void OnDayTimer()
    {
        if (_dayTimer is not null)
        {
            ShowNewDay();
            _dayTimer.Change(NextDayCheck(), Timeout.InfiniteTimeSpan);
        }
    }

    // The tick holds no time of its own: the engine works out the time left from the stored end time.
    private void OnSecond()
    {
        if (_secondTimer is not null)
        {
            ChangeTimer(engine => engine.Tick());
        }
    }

    private TimeSpan NextDayCheck()
    {
        var untilNextDay = Clock.UntilNextDay();
        return untilNextDay < LongestDayCheckWait ? untilNextDay : LongestDayCheckWait;
    }
}
