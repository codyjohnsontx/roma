using Roma.App.Days;
using Roma.Core.Days;
using Roma.Core.Timers;

namespace Roma.App.Timers;

/// <summary>
/// The timer bar at the bottom of the window. It shows what the day list gives it from the timer engine
/// and sends Pause, Resume and Stop back; it keeps no time of its own.
/// A timer that another computer runs is shown in the same place, with words that say so and without the buttons.
/// </summary>
public sealed class TimerBarViewModel : ObservableObject
{
    private readonly DayListViewModel _list;
    private bool _isVisible;
    private string _title = "";
    private string _phaseText = "";
    private string _timeText = "";
    private bool _isPaused;
    private bool _isElsewhere;

    internal TimerBarViewModel(DayListViewModel list)
    {
        _list = list;
    }

    /// <summary>A timer is running or paused, so the bar shows.</summary>
    public bool IsVisible
    {
        get => _isVisible;
        private set => Set(ref _isVisible, value);
    }

    /// <summary>The title of the item being timed.</summary>
    public string Title
    {
        get => _title;
        private set => Set(ref _title, value);
    }

    /// <summary>"Countdown", "Round 2 of 4, focus" or "Round 2 of 4, break", with ", paused" while paused.</summary>
    public string PhaseText
    {
        get => _phaseText;
        private set => Set(ref _phaseText, value);
    }

    /// <summary>The time left in the phase, such as "24:59".</summary>
    public string TimeText
    {
        get => _timeText;
        private set => Set(ref _timeText, value);
    }

    public bool IsPaused
    {
        get => _isPaused;
        private set
        {
            Set(ref _isPaused, value);
            Changed(nameof(PauseText));
            Changed(nameof(PauseName));
        }
    }

    /// <summary>
    /// The timer runs on another of the person's computers. It is only shown here, so the bar has no buttons:
    /// it can be paused and stopped only there.
    /// </summary>
    public bool IsElsewhere
    {
        get => _isElsewhere;
        private set => Set(ref _isElsewhere, value);
    }

    public string PauseText => IsPaused ? "Resume" : "Pause";
    public string PauseName => IsPaused ? "Resume the timer" : "Pause the timer";

    public void PauseOrResume() => _list.PauseOrResumeTimer();

    /// <summary>Stops the timer. Its focus time so far is logged and its item stays unchecked.</summary>
    public void Stop() => _list.StopTimer();

    /// <param name="isElsewhere">Another computer runs the timer, so it is only shown.</param>
    internal void Show(string title, TimerSetup setup, TimerPhase phase, TimeSpan left, bool isPaused, bool isElsewhere = false)
    {
        Title = title;
        PhaseText = TimerText.Phase(setup, phase, isPaused);
        TimeText = TimerText.TimeLeft(left);
        IsPaused = isPaused;
        IsElsewhere = isElsewhere;
        IsVisible = true;
    }

    internal void Hide() => IsVisible = false;
}
