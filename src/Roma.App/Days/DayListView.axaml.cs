using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Roma.Core.Days;

namespace Roma.App.Days;

/// <summary>
/// The day list screen. The view model does the work; the code here only sends clicks and keys to it
/// and puts the keyboard focus somewhere useful when a row moves, opens or goes away.
/// </summary>
public partial class DayListView : UserControl
{
    private Window? _window;
    private DayListViewModel? _followed;
    private ItemViewModel? _pickerItem;

    public DayListView()
    {
        InitializeComponent();
    }

    private DayListViewModel List => (DayListViewModel)DataContext!;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _followed = DataContext as DayListViewModel;
        if (_followed is not null)
        {
            _followed.PropertyChanged += OnListChanged;
            _followed.TimerEnding += OnTimerEnding;
            _followed.FollowClock();
        }

        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is not null)
        {
            _window.Activated += OnWindowActivated;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_followed is not null)
        {
            _followed.StopFollowingClock();
            _followed.PropertyChanged -= OnListChanged;
            _followed.TimerEnding -= OnTimerEnding;
            _followed = null;
        }

        if (_window is not null)
        {
            _window.Activated -= OnWindowActivated;
            _window = null;
        }
    }

    // Coming back to the window is a good moment to notice that a new day has started or a timer has ended.
    private void OnWindowActivated(object? sender, EventArgs e) => (DataContext as DayListViewModel)?.CatchUp();

    private void OnOpenTimer(object? sender, RoutedEventArgs e)
    {
        var item = Item(sender);
        item.OpenTimer();
        if (List.Picker is not null)
        {
            _pickerItem = item;
            TimerPicker.FocusLength();
        }
    }

    private void OnScrimPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, Scrim))
        {
            List.ClosePicker();
        }
    }

    // However the picker closes, the keyboard goes back to the title it was opened from.
    // Closing the past days puts it back on the button that opened them.
    private void OnListChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DayListViewModel.Picker) && List.Picker is null && _pickerItem is { } item)
        {
            _pickerItem = null;
            FocusOn(item, "OpenTimer");
        }
        else if (e.PropertyName == nameof(DayListViewModel.History) && _followed?.History is null)
        {
            Dispatcher.UIThread.Post(() => PastDays.Focus(MainView.FocusMethod(this)));
        }
    }

    // The bar is about to go. If the keyboard is in it, it moves to the item that was timed.
    private void OnTimerEnding(ItemKind kind, Guid id)
    {
        if (TimerBar.IsKeyboardFocusWithin
            && List.Sections.SelectMany(s => s.Items).FirstOrDefault(i => i.Kind == kind && i.Id == id) is { } item)
        {
            Dispatcher.UIThread.Post(() => FocusOn(item, "OpenTimer"));
        }
    }

    private void OnPastDays(object? sender, RoutedEventArgs e) => List.OpenHistory();

    private static SectionViewModel Section(object? sender) => (SectionViewModel)((Control)sender!).DataContext!;

    private static ItemViewModel Item(object? sender) => (ItemViewModel)((Control)sender!).DataContext!;

    private void OnToggle(object? sender, RoutedEventArgs e) => Section(sender).Toggle();

    private void OnCheckChanged(object? sender, RoutedEventArgs e)
    {
        // A check that was not applied leaves the box showing something the item is not. The box does not
        // take the item's value back while it is still reporting its own change, so it is set afterwards.
        var box = (CheckBox)sender!;
        Dispatcher.UIThread.Post(() =>
        {
            if (box.DataContext is ItemViewModel item && box.IsChecked != item.IsDone)
            {
                box.SetCurrentValue(ToggleButton.IsCheckedProperty, item.IsDone);
            }
        });
    }

    private void OnMoveUp(object? sender, RoutedEventArgs e)
    {
        var section = Section(sender);
        section.MoveUp();
        FocusOn(section, section.CanMoveUp ? "MoveUp" : "MoveDown");
    }

    private void OnMoveDown(object? sender, RoutedEventArgs e)
    {
        var section = Section(sender);
        section.MoveDown();
        FocusOn(section, section.CanMoveDown ? "MoveDown" : "MoveUp");
    }

    private void OnRename(object? sender, RoutedEventArgs e)
    {
        var section = Section(sender);
        section.StartRename();
        (FocusOn(section, "RenameBox") as TextBox)?.SelectAll();
    }

    private void OnRenameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SaveName(Section(sender));
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelRename(Section(sender));
            e.Handled = true;
        }
    }

    private void OnSaveName(object? sender, RoutedEventArgs e) => SaveName(Section(sender));

    private void OnCancelRename(object? sender, RoutedEventArgs e) => CancelRename(Section(sender));

    private void SaveName(SectionViewModel section)
    {
        section.CommitRename();
        FocusOn(section, section.IsRenaming ? "RenameBox" : "Rename");
    }

    private void CancelRename(SectionViewModel section)
    {
        section.CancelRename();
        FocusOn(section, "Rename");
    }

    private void OnNewItemKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Section(sender).AddItem();
            e.Handled = true;
        }
    }

    private void OnAddItem(object? sender, RoutedEventArgs e)
    {
        var section = Section(sender);
        section.AddItem();
        FocusOn(section, "NewItem");
    }

    private void OnNewSectionKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            List.AddSection();
            e.Handled = true;
        }
    }

    private void OnAddSection(object? sender, RoutedEventArgs e)
    {
        List.AddSection();
        NewSection.Focus();
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        var item = Item(sender);
        RemoveThenFocusNeighbour(item, item.Delete);
        if (item.IsAskingDelete)
        {
            FocusOn(item, "TodayOnly");
        }
    }

    private void OnTodayOnly(object? sender, RoutedEventArgs e)
    {
        var item = Item(sender);
        RemoveThenFocusNeighbour(item, item.RemoveFromToday);
    }

    private void OnStopRepeating(object? sender, RoutedEventArgs e)
    {
        var item = Item(sender);
        RemoveThenFocusNeighbour(item, item.StopRepeating);
    }

    private void OnKeep(object? sender, RoutedEventArgs e) => Keep(Item(sender));

    private void OnDeleteQuestionKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Keep(Item(sender));
            e.Handled = true;
        }
    }

    private void Keep(ItemViewModel item)
    {
        item.Keep();
        FocusOn(item, "Delete");
    }

    /// <summary>When the item's row goes away, focus moves to the row that took its place, or to the add row.</summary>
    private void RemoveThenFocusNeighbour(ItemViewModel item, Action remove)
    {
        var section = List.Sections.FirstOrDefault(s => s.Items.Contains(item));
        var index = section?.Items.IndexOf(item) ?? -1;
        remove();
        if (section is null || section.Items.Contains(item) || !List.Sections.Contains(section))
        {
            return;
        }

        if (section.Items.Count == 0)
        {
            FocusOn(section, "NewItem");
        }
        else
        {
            FocusOn(section.Items[Math.Min(index, section.Items.Count - 1)], "Check");
        }
    }

    /// <summary>Focuses the named control of the row that shows <paramref name="row"/>.</summary>
    private Control? FocusOn(object row, string name)
    {
        // Rows that were just added or moved get their controls in the layout pass.
        UpdateLayout();
        var control = this.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name && ReferenceEquals(c.DataContext, row));
        control?.Focus(NavigationMethod.Directional);
        return control;
    }
}
