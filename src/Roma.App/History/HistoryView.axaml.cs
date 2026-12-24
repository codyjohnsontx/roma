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
    public HistoryView()
    {
        InitializeComponent();
    }

    private HistoryViewModel History => (HistoryViewModel)DataContext!;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // The newest day, which is the one most often wanted, or the way back when there is no day yet.
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is HistoryViewModel && FocusOn<Button>(b => b.Name == "Day") is null)
            {
                BackToToday.Focus(NavigationMethod.Directional);
            }
        });
    }

    private void OnClose(object? sender, RoutedEventArgs e) => History.Close();

    private void OnOpenDay(object? sender, RoutedEventArgs e)
    {
        History.Open(((PastDayRow)((Control)sender!).DataContext!).Day);
        Scroller.Offset = default;
        FocusOn<Button>(b => b.Name == "BackToDays");
    }

    private void OnBackToDays(object? sender, RoutedEventArgs e) => GoBackToDays();

    private void OnPreviousDay(object? sender, RoutedEventArgs e) => Step(History.OpenPreviousDay);

    private void OnNextDay(object? sender, RoutedEventArgs e) => Step(History.OpenNextDay);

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

    private void OnKey(object? sender, KeyEventArgs e)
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
            days[to].Focus(NavigationMethod.Directional);
        }
    }

    /// <summary>Goes back to the days to pick from, with the focus on the day that was open.</summary>
    private void GoBackToDays()
    {
        var day = History.Day?.Day;
        History.BackToDays();
        UpdateLayout();
        DayButtons().FirstOrDefault(b => ((PastDayRow)b.DataContext!).Day == day)?.Focus(NavigationMethod.Directional);
    }

    /// <summary>Shows the day before or after. The focus stays on the button used while there is a further day that way.</summary>
    private void Step(Action step)
    {
        step();
        Scroller.Offset = default;
        UpdateLayout();
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Control { IsEffectivelyEnabled: true })
        {
            FocusOn<Button>(b => b.Name is "PreviousDay" or "NextDay" && b.IsEffectivelyEnabled);
        }
    }

    private T? FocusOn<T>(Func<T, bool> which)
        where T : Control
    {
        // Rows that were just made get their controls in the layout pass.
        UpdateLayout();
        var control = this.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible && which(c));
        control?.Focus(NavigationMethod.Directional);
        return control;
    }
}
