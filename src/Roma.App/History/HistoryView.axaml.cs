using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Roma.App.History;

/// <summary>
/// The past days view. The view model does the work; the code here sends clicks and keys to it,
/// keeps the keyboard focus on something useful and scrolls a day that has nothing to focus.
/// </summary>
public partial class HistoryView : UserControl
{
    private HistoryViewModel? _watched;

    // Where the focus last was in this view, which it no longer says once the row is gone or the window is not active.
    private Control? _focused;
    private DateOnly? _focusedDay;

    public HistoryView()
    {
        InitializeComponent();
        AddHandler(GotFocusEvent, (_, e) =>
        {
            _focused = e.Source as Control;
            _focusedDay = (_focused?.DataContext as PastDayRow)?.Day;
        });
    }

    private HistoryViewModel History => (HistoryViewModel)DataContext!;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is HistoryViewModel)
            {
                FocusNewestDay();
            }
        });
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_watched is not null)
        {
            _watched.Refreshing -= OnRefreshing;
        }

        _watched = DataContext as HistoryViewModel;
        if (_watched is not null)
        {
            _watched.Refreshing += OnRefreshing;
        }
    }

    // A refresh makes new rows, so the focus goes to the new row of the day that had it.
    private void OnRefreshing(object? sender, EventArgs e)
    {
        var (focused, day) = (_focused, _focusedDay);
        Dispatcher.UIThread.Post(() =>
        {
            UpdateLayout();
            if (DataContext is HistoryViewModel && !IsFocusBesideThis() && !IsShowing(focused) && !FocusDay(day))
            {
                FocusNewestDay();
            }
        });
    }

    /// <summary>Puts the focus back where it last was in this view, or on the newest day when that is gone.</summary>
    internal void TakeFocus()
    {
        UpdateLayout();
        if (IsShowing(_focused))
        {
            _focused!.Focus(MainView.FocusMethod(this));
        }
        else if (!FocusDay(_focusedDay))
        {
            FocusNewestDay();
        }
    }

    private bool IsShowing(Control? control) => control is { IsEffectivelyVisible: true } && this.IsVisualAncestorOf(control);

    // The keyboard is in the timer bar, where a refresh of the days leaves it.
    private bool IsFocusBesideThis() =>
        TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control { IsEffectivelyVisible: true } focused
        && !this.IsVisualAncestorOf(focused)
        && !focused.IsVisualAncestorOf(this);

    private void OnClose(object? sender, RoutedEventArgs e) => History.Close();

    private void OnOpenDay(object? sender, RoutedEventArgs e)
    {
        History.Open(((PastDayRow)((Control)sender!).DataContext!).Day);
        Scroller.Offset = default;
        FocusOn<Button>(b => b.Name == "BackToDays");
    }

    private void OnBackToDays(object? sender, RoutedEventArgs e) => GoBackToDays();

    private void OnShowOlderDays(object? sender, RoutedEventArgs e)
    {
        var shown = History.Months.Count;
        History.ShowOlderDays();
        if (History.Months.Count > shown)
        {
            var first = History.Months[shown].Days[0];
            FocusOn<Button>(b => ReferenceEquals(b.DataContext, first));
        }
    }

    internal void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape when History.IsShowingDays:
                History.Close();
                break;
            case Key.Escape:
                GoBackToDays();
                break;
            // The arrows walk the days to pick from, as they would a list.
            case Key.Down or Key.Up when FocusedDay() is { } from:
                FocusDayNextTo(from, e.Key == Key.Down ? +1 : -1);
                break;
            // A past day's rows cannot take the focus, so without these keys it could not be scrolled from the keyboard.
            case Key.Down:
                Scroller.LineDown();
                break;
            case Key.Up:
                Scroller.LineUp();
                break;
            case Key.PageDown:
                Scroller.PageDown();
                break;
            case Key.PageUp:
                Scroller.PageUp();
                break;
            case Key.Home:
                Scroller.ScrollToHome();
                break;
            case Key.End:
                Scroller.ScrollToEnd();
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    private IEnumerable<Button> DayButtons() =>
        this.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.DataContext is PastDayRow);

    private Button? FocusedDay() =>
        TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Button { DataContext: PastDayRow } day ? day : null;

    /// <summary>Moves the focus one day down or up. At either end of the days it stays where it is.</summary>
    private void FocusDayNextTo(Button from, int step)
    {
        var days = DayButtons().ToList();
        var to = days.IndexOf(from) + step;
        if (to >= 0 && to < days.Count)
        {
            days[to].Focus(MainView.FocusMethod(this));
        }
    }

    /// <summary>Goes back to the days to pick from, with the focus on the day that was open.</summary>
    private void GoBackToDays()
    {
        var day = History.Day?.Day;
        History.BackToDays();
        FocusDay(day);
    }

    private bool FocusDay(DateOnly? day) => FocusOn<Button>(b => b.DataContext is PastDayRow row && row.Day == day) is not null;

    /// <summary>Focuses the newest day, which is the one most often wanted, or the way back when there is no day yet.</summary>
    private void FocusNewestDay()
    {
        if (FocusOn<Button>(b => b.Name == "Day") is null)
        {
            BackToToday.Focus(MainView.FocusMethod(this));
        }
    }

    private T? FocusOn<T>(Func<T, bool> which)
        where T : Control
    {
        // Rows that were just made get their controls in the layout pass.
        UpdateLayout();
        var control = this.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible && which(c));
        control?.Focus(MainView.FocusMethod(this));
        return control;
    }
}
