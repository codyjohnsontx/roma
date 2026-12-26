using System.Globalization;
using System.Runtime.CompilerServices;
using Roma.App.Days;
using Roma.Core.Days;

namespace Roma.App.Timers;

/// <summary>
/// The timer picker for one item: a countdown or rounds, with presets and custom lengths.
/// It opens filled in with the item's saved setup, or with 25 minutes when the item has none.
/// The fields hold what was typed; <see cref="Setup"/> is the timer they describe, once every one is in range.
/// </summary>
public sealed class TimerPickerViewModel : ObservableObject
{
    /// <summary>The most rounds the picker takes. The limits on minutes are <see cref="TimerSetup"/>'s own.</summary>
    public const int MaxRounds = 20;

    private const int DefaultMinutes = 25;
    private const int DefaultBreakMinutes = 5;

    private readonly DayListViewModel _list;
    private bool _isRounds;
    private string _minutes;
    private string _focusMinutes;
    private string _breakMinutes;
    private string _rounds;
    private bool _remember;
    private string? _stopsText;
    private bool _isGone;
    private bool _isWaiting;

    internal TimerPickerViewModel(DayListViewModel list, ItemViewModel item)
    {
        _list = list;
        ItemKind = item.Kind;
        ItemId = item.Id;
        Title = item.Title;
        var saved = item.TimerSetup;
        _isRounds = saved?.Kind == TimerKind.Rounds;
        _minutes = Text(saved is { Kind: TimerKind.Countdown } ? saved.FocusMinutes : DefaultMinutes);
        _focusMinutes = Text(_isRounds ? saved!.FocusMinutes : DefaultMinutes);
        _breakMinutes = Text(_isRounds ? saved!.BreakMinutes : DefaultBreakMinutes);
        _rounds = Text(_isRounds ? saved!.Rounds : TimerSetup.DefaultRounds);
        _remember = saved is not null;
        CountdownPresets = [.. TimerPresets.Countdowns.Select(preset => new TimerPresetViewModel(preset, Choose))];
        RoundsPresets = [.. TimerPresets.Rounds.Select(preset => new TimerPresetViewModel(preset, Choose))];
        ShowPresets();
    }

    public ItemKind ItemKind { get; }
    public Guid ItemId { get; }

    /// <summary>The title of the item the timer is for.</summary>
    public string Title { get; }

    public IReadOnlyList<TimerPresetViewModel> CountdownPresets { get; }
    public IReadOnlyList<TimerPresetViewModel> RoundsPresets { get; }

    /// <summary>One countdown. Setting it to false does nothing: choose <see cref="IsRounds"/> instead.</summary>
    public bool IsCountdown
    {
        get => !_isRounds;
        set
        {
            if (value)
            {
                SetKind(isRounds: false);
            }
        }
    }

    /// <summary>Focus rounds with breaks. Setting it to false does nothing: choose <see cref="IsCountdown"/> instead.</summary>
    public bool IsRounds
    {
        get => _isRounds;
        set
        {
            if (value)
            {
                SetKind(isRounds: true);
            }
        }
    }

    /// <summary>The countdown's length in minutes, as typed.</summary>
    public string Minutes
    {
        get => _minutes;
        set => SetField(ref _minutes, value);
    }

    public string FocusMinutes
    {
        get => _focusMinutes;
        set => SetField(ref _focusMinutes, value);
    }

    public string BreakMinutes
    {
        get => _breakMinutes;
        set => SetField(ref _breakMinutes, value);
    }

    public string Rounds
    {
        get => _rounds;
        set => SetField(ref _rounds, value);
    }

    /// <summary>Save the setup on the item at Start. Checked to begin with when the item already has a setup.</summary>
    public bool Remember
    {
        get => _remember;
        set => Set(ref _remember, value);
    }

    public string RememberText => $"Remember this setup for {Title}";

    /// <summary>Another computer took the item off today's list while the picker was open.</summary>
    public bool IsGone
    {
        get => _isGone;
        internal set
        {
            if (value != _isGone)
            {
                _isGone = value;
                FieldsChanged();
            }
        }
    }

    /// <summary>Another computer moved the item to a section that has not arrived here, so it cannot be changed for now.</summary>
    public bool IsWaiting
    {
        get => _isWaiting;
        internal set
        {
            if (value != _isWaiting)
            {
                _isWaiting = value;
                FieldsChanged();
            }
        }
    }

    /// <summary>Why the timer cannot start: the item is gone or waits for its section, or which field is out of range and what it takes. Null when it can.</summary>
    public string? Problem => _isGone
        ? "This item was taken off today's list on another computer."
        : _isWaiting
        ? "This item's section has not arrived on this computer yet."
        : _isRounds
        ? OutOfRange("Focus minutes", _focusMinutes, TimerSetup.MinMinutes, TimerSetup.MaxMinutes)
            ?? OutOfRange("Break minutes", _breakMinutes, TimerSetup.MinMinutes, TimerSetup.MaxMinutes)
            ?? OutOfRange("Rounds", _rounds, TimerSetup.MinRounds, MaxRounds)
        : OutOfRange("Minutes", _minutes, TimerSetup.MinMinutes, TimerSetup.MaxMinutes);

    /// <summary>The timer the fields describe, or null while <see cref="Problem"/> says one is out of range.</summary>
    public TimerSetup? Setup => Problem is not null
        ? null
        : _isRounds
            ? TimerSetup.FocusRounds(Whole(_focusMinutes), Whole(_breakMinutes), Whole(_rounds))
            : TimerSetup.Countdown(Whole(_minutes));

    public bool CanStart => Problem is null;

    public string StartName => $"Start the timer for {Title}";

    /// <summary>Which running or paused timer Start will stop, or null when there is none.</summary>
    public string? StopsText
    {
        get => _stopsText;
        internal set => Set(ref _stopsText, value);
    }

    /// <summary>Starts the timer and closes the picker. Does nothing while a field is out of range.</summary>
    public void Start() => _list.StartTimer();

    /// <summary>Closes the picker. Nothing is started or saved.</summary>
    public void Cancel() => _list.ClosePicker();

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    // Digits only: no sign, no decimal point and no thousands separator.
    private static bool IsWhole(string text, out int number) =>
        int.TryParse(text.AsSpan().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number);

    private static int Whole(string text) => IsWhole(text, out var number) ? number : 0;

    private static string? OutOfRange(string field, string text, int min, int max) =>
        IsWhole(text, out var number) && number >= min && number <= max
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"{field} must be a whole number from {min} to {max}.");

    private void Choose(TimerSetup preset)
    {
        if (preset.Kind == TimerKind.Countdown)
        {
            Minutes = Text(preset.FocusMinutes);
        }
        else
        {
            FocusMinutes = Text(preset.FocusMinutes);
            BreakMinutes = Text(preset.BreakMinutes);
        }

        // The fields may hold the same numbers written another way, such as " 25", and then they did not change.
        ShowPresets();
    }

    private void SetKind(bool isRounds)
    {
        if (isRounds != _isRounds)
        {
            _isRounds = isRounds;
            Changed(nameof(IsCountdown));
            Changed(nameof(IsRounds));
            FieldsChanged();
        }
    }

    private void SetField(ref string field, string? value, [CallerMemberName] string? property = null)
    {
        value ??= "";
        if (value != field)
        {
            field = value;
            Changed(property);
            FieldsChanged();
        }
    }

    private void FieldsChanged()
    {
        ShowPresets();
        Changed(nameof(Problem));
        Changed(nameof(Setup));
        Changed(nameof(CanStart));
    }

    private void ShowPresets()
    {
        foreach (var preset in CountdownPresets)
        {
            preset.Show(IsWhole(_minutes, out var minutes) && minutes == preset.Setup.FocusMinutes);
        }

        foreach (var preset in RoundsPresets)
        {
            preset.Show(
                IsWhole(_focusMinutes, out var focus) && focus == preset.Setup.FocusMinutes
                && IsWhole(_breakMinutes, out var rest) && rest == preset.Setup.BreakMinutes);
        }
    }
}

/// <summary>One preset of the picker. It shows as chosen while the fields hold its lengths.</summary>
public sealed class TimerPresetViewModel : ObservableObject
{
    private readonly Action<TimerSetup> _choose;
    private bool _isSelected;

    internal TimerPresetViewModel(TimerSetup setup, Action<TimerSetup> choose)
    {
        Setup = setup;
        _choose = choose;
    }

    public TimerSetup Setup { get; }

    /// <summary>"25 min" for a countdown, "25/5" for rounds.</summary>
    public string Text => Setup.Kind == TimerKind.Countdown
        ? Setup.Describe()
        : string.Create(CultureInfo.InvariantCulture, $"{Setup.FocusMinutes}/{Setup.BreakMinutes}");

    public string Name => Setup.Kind == TimerKind.Countdown
        ? string.Create(CultureInfo.InvariantCulture, $"{Setup.FocusMinutes} minutes")
        : string.Create(CultureInfo.InvariantCulture, $"{Setup.FocusMinutes} minutes focus, {Setup.BreakMinutes} minutes break");

    /// <summary>Setting it to true puts the preset's lengths in the picker's fields.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value)
            {
                _choose(Setup);
            }
            else
            {
                Show(false);
            }
        }
    }

    internal void Show(bool selected) => Set(ref _isSelected, selected, nameof(IsSelected));
}
