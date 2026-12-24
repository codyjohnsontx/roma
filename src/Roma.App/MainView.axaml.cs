using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Roma.App.Days;
using Roma.App.History;
using Roma.Core.Days;

namespace Roma.App;

/// <summary>
/// Everything in the window: today's list or the past days, with the timer bar and the save error below them
/// and the timer picker over them.
/// </summary>
public partial class MainView : UserControl
{
    private DayListViewModel? _followed;

    public MainView()
    {
        InitializeComponent();
        // Seen on the way down to the control they are meant for, so a control that handles them cannot hide them.
        AddHandler(KeyDownEvent, (_, _) => UsingKeyboard = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => UsingKeyboard = false, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>The window was last used with the keyboard, not with the mouse.</summary>
    public bool UsingKeyboard { get; private set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _followed = DataContext as DayListViewModel;
        if (_followed is not null)
        {
            _followed.PropertyChanged += OnListChanged;
            _followed.TimerEnding += OnTimerEnding;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_followed is not null)
        {
            _followed.PropertyChanged -= OnListChanged;
            _followed.TimerEnding -= OnTimerEnding;
            _followed = null;
        }
    }

    private void OnListChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DayListViewModel.Picker) && _followed?.Picker is not null)
        {
            Dispatcher.UIThread.Post(TimerPicker.FocusLength);
        }
    }

    private void OnScrimPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, Scrim))
        {
            _followed?.ClosePicker();
        }
    }

    private HistoryView? ShownPastDays() => this.GetVisualDescendants().OfType<HistoryView>().FirstOrDefault(v => v.IsEffectivelyVisible);

    private void OnTimerBarKey(object? sender, KeyEventArgs e) => ShownPastDays()?.OnKey(sender, e);

    // The bar is about to go. If the keyboard is in it, it moves to the past days while they are open,
    // and otherwise to the item that was timed.
    private void OnTimerEnding(ItemKind kind, Guid id)
    {
        if (!TimerBar.IsKeyboardFocusWithin)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (ShownPastDays() is { } pastDays)
            {
                pastDays.TakeFocus();
            }
            else
            {
                DayList.FocusItem(kind, id);
            }
        });
    }

    /// <summary>
    /// How to move the focus from code inside this view: with the focus outline while the keyboard is in use,
    /// and without it after a mouse click, when the outline would only be noise.
    /// </summary>
    internal static NavigationMethod FocusMethod(Visual from) =>
        from.FindAncestorOfType<MainView>(includeSelf: true) is { UsingKeyboard: false } ? NavigationMethod.Pointer : NavigationMethod.Directional;
}
