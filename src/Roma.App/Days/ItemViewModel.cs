using System.Globalization;
using Roma.Core.Days;

namespace Roma.App.Days;

/// <summary>One item row of the day list.</summary>
public sealed class ItemViewModel : ObservableObject
{
    private readonly DayListViewModel _list;
    private string _title = "";
    private bool _isDone;
    private string? _carriedText;
    private string? _setupText;
    private bool _isAskingDelete;
    private bool _isTimed;

    internal ItemViewModel(DayListViewModel list, DayItem item)
    {
        _list = list;
        Kind = item.Kind;
        Id = item.Id;
        Update(item);
    }

    public ItemKind Kind { get; }
    public Guid Id { get; }

    /// <summary>A routine item, which comes back every day.</summary>
    public bool IsEveryDay => Kind == ItemKind.Routine;

    public string Title
    {
        get => _title;
        private set => Set(ref _title, value);
    }

    /// <summary>
    /// Checking or unchecking the row saves at once. The value stays as it was when the change is not made,
    /// which happens when a new day started after the row was shown.
    /// </summary>
    public bool IsDone
    {
        get => _isDone;
        set
        {
            if (value != _isDone)
            {
                _list.SetDone(this, value);
            }
        }
    }

    /// <summary>"carried from yesterday" or "carried 3 days" for a carried one-off item, otherwise null.</summary>
    public string? CarriedText
    {
        get => _carriedText;
        private set => Set(ref _carriedText, value);
    }

    /// <summary>The saved timer setup, such as "30 min", or null when the item has none.</summary>
    public string? SetupText
    {
        get => _setupText;
        private set => Set(ref _setupText, value);
    }

    /// <summary>The row is asking whether to remove the routine item from today only or stop it repeating.</summary>
    public bool IsAskingDelete
    {
        get => _isAskingDelete;
        internal set => Set(ref _isAskingDelete, value);
    }

    /// <summary>This item's timer is running or paused, so the row shows a dot.</summary>
    public bool IsTimed
    {
        get => _isTimed;
        internal set
        {
            Set(ref _isTimed, value);
            Changed(nameof(TagsText));
        }
    }

    /// <summary>The tags as one phrase for screen readers, or null when there are none.</summary>
    public string? TagsText
    {
        get
        {
            string?[] tags = [IsEveryDay ? "every day" : null, CarriedText, SetupText, IsTimed ? "timer on" : null];
            var text = string.Join(", ", tags.Where(t => t is not null));
            return text.Length == 0 ? null : text;
        }
    }

    public string TimerName => $"Timer for {Title}";
    public string DeleteName => $"Delete {Title}";
    public string DeleteQuestion => $"Remove \u201c{Title}\u201d from today only, or stop it repeating?";
    public string TodayOnlyName => $"Remove {Title} from today only";
    public string StopRepeatingName => $"Stop repeating {Title}";
    public string KeepName => $"Keep {Title}";

    /// <summary>The saved timer setup the picker opens with, or null when the item has none.</summary>
    internal TimerSetup? TimerSetup { get; private set; }

    /// <summary>Opens the timer picker for this item.</summary>
    public void OpenTimer() => _list.OpenPicker(this);

    /// <summary>Deletes a one-off item at once. A routine item asks first.</summary>
    public void Delete() => _list.Delete(this);

    public void RemoveFromToday() => _list.RemoveFromToday(this);

    public void StopRepeating() => _list.StopRepeating(this);

    public void Keep() => IsAskingDelete = false;

    internal void Update(DayItem item)
    {
        Title = item.Title;
        CarriedText = item.CarriedDays switch
        {
            <= 0 => null,
            1 => "carried from yesterday",
            _ => string.Create(CultureInfo.CurrentCulture, $"carried {item.CarriedDays} days"),
        };
        TimerSetup = item.TimerSetup;
        SetupText = item.TimerSetup?.Describe();
        _isDone = item.IsDone;
        Changed(nameof(IsDone));
        Changed(nameof(TagsText));
        Changed(nameof(TimerName));
        Changed(nameof(DeleteName));
        Changed(nameof(DeleteQuestion));
        Changed(nameof(TodayOnlyName));
        Changed(nameof(StopRepeatingName));
        Changed(nameof(KeepName));
    }
}
