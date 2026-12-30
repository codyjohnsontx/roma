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
    private FocusPlace? _focusBefore;

    public DayListView()
    {
        InitializeComponent();
        AccountNotice.Menu = AccountMenu;
        SyncNotice.Menu = AccountMenu;
        SyncNotice.SignOut = () => _followed?.Account?.SignOut() ?? Task.CompletedTask;
    }

    private DayListViewModel List => (DayListViewModel)DataContext!;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _followed = DataContext as DayListViewModel;
        if (_followed is not null)
        {
            _followed.PropertyChanged += OnListChanged;
            _followed.ShowingPulled += OnShowingPulled;
            _followed.ShownPulled += OnShownPulled;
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
            _followed.ShowingPulled -= OnShowingPulled;
            _followed.ShownPulled -= OnShownPulled;
            _followed = null;
        }

        if (_window is not null)
        {
            _window.Activated -= OnWindowActivated;
            _window = null;
        }
    }

    // The messages below the list take at most half of the room, however long they are and however small the window is.
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Notices.MaxHeight = e.NewSize.Height / 2;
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
        }
    }

    // However the picker closes, the keyboard goes back to the title it was opened from.
    // Closing the past days puts it back on the button that opened them.
    private void OnListChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DayListViewModel.Picker) && List.Picker is null && _pickerItem is { } item)
        {
            _pickerItem = null;
            FocusItem(item.Kind, item.Id);
        }
        else if (e.PropertyName == nameof(DayListViewModel.History) && _followed?.History is null)
        {
            Dispatcher.UIThread.Post(() => PastDays.Focus(MainView.FocusMethod(this)));
        }
    }

    // A row that moves gets new controls, so the one with the keyboard focus would lose it.
    private void OnShowingPulled()
    {
        _focusBefore = null;
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control { Name: { } name, DataContext: { } row } control
            && this.IsVisualAncestorOf(control))
        {
            var section = List.Sections.FirstOrDefault(s => ReferenceEquals(s, row) || s.Items.Contains(row) || s.Targets.Contains(row));
            _focusBefore = new(control, name, row, section, section is null ? -1 : List.Sections.IndexOf(section), section?.Items.IndexOf((row as ItemViewModel)!) ?? -1,
                control is TextBox box ? (box.SelectionStart, box.SelectionEnd) : null);
        }
    }

    private void OnShownPulled()
    {
        if (_focusBefore is not { } before)
        {
            return;
        }

        _focusBefore = null;
        UpdateLayout();
        if (before.Control.IsFocused && CanHoldFocus(before.Control) && this.IsVisualAncestorOf(before.Control))
        {
            return;
        }

        var method = MainView.FocusMethod(this);
        // An item whose section was deleted elsewhere has a new row in the section it moved to.
        var row = before.Row is ItemViewModel item ? FindItem(item.Kind, item.Id) ?? before.Row : before.Row;
        if (FocusOn(row, before.Name, method) is { } control)
        {
            if (control is TextBox box && before.Selection is var (start, end))
            {
                box.SelectionStart = start;
                box.SelectionEnd = end;
            }
        }
        else if (List.Sections.FirstOrDefault(s => s.Items.Contains(row)) is { } holder)
        {
            if (FocusOn(row, "OpenTimer", method) is null)
            {
                FocusSection(holder, method);
            }
        }
        else if (before.Section is { } section && List.Sections.Contains(section))
        {
            if (before.Index >= 0)
            {
                // The row is gone, so the focus goes where it goes when a row is deleted here.
                FocusNeighbour(section, before.Index, method);
            }
            else if (section.IsAskingDelete)
            {
                FocusOnQuestion(section, method);
            }
            else
            {
                FocusSection(section, method);
            }
        }
        else if (before.SectionIndex >= 0)
        {
            FocusSectionAt(before.SectionIndex, method);
        }
        else
        {
            PastDays.Focus(method);
        }
    }

    /// <summary>Focuses the title of an item, or the first button of the screen when the item's row is not showing.</summary>
    internal void FocusItem(ItemKind kind, Guid id)
    {
        if (FindItem(kind, id) is not { } item || FocusOn(item, "OpenTimer") is null)
        {
            PastDays.Focus(MainView.FocusMethod(this));
        }
    }

    private ItemViewModel? FindItem(ItemKind kind, Guid id) =>
        List.Sections.SelectMany(s => s.Items).FirstOrDefault(i => i.Kind == kind && i.Id == id);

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

    private void OnDeleteSection(object? sender, RoutedEventArgs e)
    {
        var section = Section(sender);
        section.AskDelete();
        FocusOnQuestion(section);
    }

    private void OnConfirmDelete(object? sender, RoutedEventArgs e)
    {
        var section = Section(sender);
        ChangeThenFocus(section, section.Delete, moveItemsTo: null);
    }

    private void OnMoveTo(object? sender, RoutedEventArgs e)
    {
        var target = (MoveTargetViewModel)((Control)sender!).DataContext!;
        var section = List.Sections.First(s => s.Targets.Contains(target));
        ChangeThenFocus(section, target.Choose, target.Id);
    }

    private void OnReplace(object? sender, RoutedEventArgs e) => Replace(Section(sender));

    private void OnReplacementKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Replace(Section(sender));
            e.Handled = true;
        }
    }

    private void OnKeepSection(object? sender, RoutedEventArgs e) => KeepSection(Section(sender));

    private void OnSectionQuestionKey(object? sender, KeyEventArgs e)
    {
        // The question of the items without a section cannot be closed.
        if (e.Key == Key.Escape && Section(sender).IsReal)
        {
            KeepSection(Section(sender));
            e.Handled = true;
        }
    }

    private void KeepSection(SectionViewModel section)
    {
        section.KeepSection();
        if (FocusOn(section, "DeleteSection") is null)
        {
            FocusSection(section);
        }
    }

    private void Replace(SectionViewModel section)
    {
        var before = List.Sections.Select(s => s.Id).ToHashSet();
        ChangeThenFocus(section, section.Replace, moveItemsTo: null);
        // The new section holds the items now.
        if (List.Sections.FirstOrDefault(s => !before.Contains(s.Id)) is { } added)
        {
            FocusSection(added);
        }
    }

    /// <summary>
    /// After a section is deleted, the focus goes to the section that took its items, or else to the one that took its place.
    /// When it is still there, the question has changed or stays, and the focus goes to its first answer.
    /// </summary>
    private void ChangeThenFocus(SectionViewModel section, Action change, Guid? moveItemsTo)
    {
        var index = List.Sections.IndexOf(section);
        change();
        if (List.Sections.Contains(section))
        {
            FocusOnQuestion(section);
        }
        else if (List.Sections.FirstOrDefault(s => s.Id == moveItemsTo) is { } target)
        {
            FocusSection(target);
        }
        else
        {
            FocusSectionAt(index);
        }
    }

    private void FocusOnQuestion(SectionViewModel section, NavigationMethod method = NavigationMethod.Directional)
    {
        if (section.CanDeleteAtOnce)
        {
            FocusOn(section, "ConfirmDelete", method);
        }
        else if (section.NeedsNewSection)
        {
            FocusOn(section, "ReplacementName", method);
        }
        else
        {
            FocusOn(section.Targets[0], "MoveTo", method);
        }
    }

    /// <summary>Focuses the header of a section, which is a text box while the section is being renamed.</summary>
    private void FocusSection(SectionViewModel section, NavigationMethod method = NavigationMethod.Directional) =>
        FocusOn(section, section.IsRenaming ? "RenameBox" : "Toggle", method);

    /// <summary>Focuses the section that took the place of one that went away, or the box for a new one when none is left.</summary>
    private void FocusSectionAt(int index, NavigationMethod method = NavigationMethod.Directional)
    {
        if (List.Sections.Count > 0)
        {
            FocusSection(List.Sections[Math.Min(index, List.Sections.Count - 1)], method);
        }
        else
        {
            NewSection.Focus(method);
        }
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

    /// <summary>
    /// When the item's row goes away, focus moves to the row that took its place, or to the add row.
    /// The items without a section have no add row. Their box goes away with the last one, and focus moves to the next section.
    /// </summary>
    private void RemoveThenFocusNeighbour(ItemViewModel item, Action remove)
    {
        var section = List.Sections.FirstOrDefault(s => s.Items.Contains(item));
        if (section is null)
        {
            return;
        }

        var sectionIndex = List.Sections.IndexOf(section);
        var index = section.Items.IndexOf(item);
        remove();
        if (!List.Sections.Contains(section))
        {
            FocusSectionAt(sectionIndex);
        }
        else if (!section.Items.Contains(item))
        {
            FocusNeighbour(section, index, NavigationMethod.Directional);
        }
    }

    private void FocusNeighbour(SectionViewModel section, int index, NavigationMethod method)
    {
        if (section.Items.Count == 0)
        {
            FocusOn(section, "NewItem", method);
        }
        else
        {
            var item = section.Items[Math.Min(index, section.Items.Count - 1)];
            FocusOn(item, item.IsAskingDelete ? "TodayOnly" : "Check", method);
        }
    }

    /// <summary>Focuses the named control of the row that shows <paramref name="row"/>. Null when it is not there, hidden or disabled.</summary>
    private Control? FocusOn(object row, string name, NavigationMethod method = NavigationMethod.Directional)
    {
        // Rows that were just added or moved get their controls in the layout pass.
        UpdateLayout();
        var control = this.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name && ReferenceEquals(c.DataContext, row) && CanHoldFocus(c));
        control?.Focus(method);
        return control;
    }

    private static bool CanHoldFocus(Control control) => control is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true };

    /// <summary>Where the keyboard focus was: a control of a row, the place of its section, and for an item its place in there.</summary>
    private sealed record FocusPlace(Control Control, string Name, object Row, SectionViewModel? Section, int SectionIndex, int Index, (int Start, int End)? Selection);
}
