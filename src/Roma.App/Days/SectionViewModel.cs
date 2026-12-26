using System.Collections.ObjectModel;
using System.Globalization;
using Roma.Core.Days;

namespace Roma.App.Days;

/// <summary>
/// One section box of the day list: its header, its items and its add row, and the question it asks before it is deleted.
/// The box of the items whose section is gone (<see cref="Checklist.NoSection"/>) is one too. It is no section,
/// so it has nothing to rename, move, delete or add to, and it always asks where its items belong.
/// So is the box of the items whose section has not arrived (<see cref="Checklist.SectionNotArrived"/>), which asks nothing
/// and only shows its items.
/// </summary>
public sealed class SectionViewModel : ObservableObject
{
    private readonly DayListViewModel _list;
    private string _name = "";
    private int _doneCount;
    private bool _isCollapsed;
    private bool _canMoveUp;
    private bool _canMoveDown;
    private bool _isRenaming;
    private string _renameText = "";
    private string _newItemTitle = "";
    private bool _newItemEveryDay;
    private bool _isAskingDelete;
    private int _keptCount;
    private string _replacementName = "";

    internal SectionViewModel(DayListViewModel list, Guid id)
    {
        _list = list;
        Id = id;
        _isAskingDelete = id == Checklist.NoSection;
    }

    public Guid Id { get; }
    public ObservableCollection<ItemViewModel> Items { get; } = [];

    /// <summary>False for the boxes of the items whose section is gone or has not arrived.</summary>
    public bool IsReal => Id != Checklist.NoSection && !IsNotArrived;

    /// <summary>True for the box of the items whose section has not arrived.</summary>
    public bool IsNotArrived => Id == Checklist.SectionNotArrived;

    /// <summary>What the box of the items whose section has not arrived says about them.</summary>
    public string NotArrivedText => Items.Count == 1
        ? "The section of this item has not arrived on this computer yet. The item goes to it by itself once it does, and cannot be changed until then."
        : "The section of these items has not arrived on this computer yet. They go to it by themselves once it does, and cannot be changed until then.";

    /// <summary>The other sections, each a place the items can move to.</summary>
    public ObservableCollection<MoveTargetViewModel> Targets { get; } = [];

    public string Name
    {
        get => _name;
        private set => Set(ref _name, value);
    }

    /// <summary>The done count beside the name, such as "1/3".</summary>
    public string CountText => string.Create(CultureInfo.CurrentCulture, $"{_doneCount}/{Items.Count}");

    /// <summary>Collapsed on this computer only. A collapsed section shows just its header.</summary>
    public bool IsCollapsed
    {
        get => _isCollapsed;
        internal set
        {
            Set(ref _isCollapsed, value);
            Changed(nameof(ToggleName));
        }
    }

    public bool CanMoveUp
    {
        get => _canMoveUp;
        private set => Set(ref _canMoveUp, value);
    }

    public bool CanMoveDown
    {
        get => _canMoveDown;
        private set => Set(ref _canMoveDown, value);
    }

    /// <summary>The header shows a text box for the name in place of the name.</summary>
    public bool IsRenaming
    {
        get => _isRenaming;
        internal set => Set(ref _isRenaming, value);
    }

    public string RenameText
    {
        get => _renameText;
        set => Set(ref _renameText, value);
    }

    public string NewItemTitle
    {
        get => _newItemTitle;
        set => Set(ref _newItemTitle, value);
    }

    /// <summary>The "every day" box of the add row: the new item will be a routine item.</summary>
    public bool NewItemEveryDay
    {
        get => _newItemEveryDay;
        set => Set(ref _newItemEveryDay, value);
    }

    /// <summary>The box shows the question below its header: whether to delete the section, and where its items go.</summary>
    public bool IsAskingDelete
    {
        get => _isAskingDelete;
        private set => Set(ref _isAskingDelete, value);
    }

    /// <summary>The name of the new section that takes the items when there is no other one.</summary>
    public string ReplacementName
    {
        get => _replacementName;
        set => Set(ref _replacementName, value);
    }

    /// <summary>The section keeps no items, so one answer deletes it.</summary>
    public bool CanDeleteAtOnce => IsReal && _keptCount == 0;

    /// <summary>The items need a section and there is no other one, so the question asks for the name of a new one.</summary>
    public bool NeedsNewSection => _keptCount > 0 && Targets.Count == 0;

    /// <summary>The question offers the other sections to move the items to.</summary>
    public bool OffersTargets => _keptCount > 0 && Targets.Count > 0;

    /// <summary>The question has a button besides the other sections: the one that deletes or moves, or Cancel.</summary>
    public bool HasAnswerButtons => IsReal || NeedsNewSection;

    /// <summary>
    /// What is asked. It counts every item the section keeps, and says how many of them today's list does not show:
    /// those done on an earlier day, taken off today or no longer repeating.
    /// </summary>
    public string DeleteQuestion
    {
        get
        {
            var one = _keptCount == 1;
            var hidden = _keptCount - Items.Count;
            var notToday = hidden <= 0 ? ""
                : hidden == _keptCount ? one ? " It is not on today\u2019s list." : " None of them is on today\u2019s list."
                : hidden == 1 ? " 1 of them is not on today\u2019s list."
                : string.Create(CultureInfo.CurrentCulture, $" {hidden} of them are not on today\u2019s list.");
            var count = string.Create(CultureInfo.CurrentCulture, $"{_keptCount} {(one ? "item" : "items")}");
            if (!IsReal)
            {
                var lost = $"{count} lost {(one ? "its" : "their")} section, because it was deleted.{notToday}";
                return NeedsNewSection
                    ? $"{lost} There is no section left, so name a new one for {(one ? "it" : "them")}."
                    : $"{lost} Choose the section {(one ? "it moves" : "they move")} to.";
            }

            var ask = $"Delete the section \u201c{Name}\u201d?";
            return CanDeleteAtOnce ? $"{ask} It has no items."
                : NeedsNewSection ? $"{ask} Its {count} {(one ? "needs" : "need")} a section and there is no other one, so name a new one for {(one ? "it" : "them")}.{notToday}"
                : $"{ask} Its {count} {(one ? "moves" : "move")} to the section you choose.{notToday}";
        }
    }

    public string ToggleName => string.Create(
        CultureInfo.CurrentCulture,
        $"{(IsCollapsed ? "Expand" : "Collapse")} {Name}, {_doneCount} of {Items.Count} done");

    public string MoveUpName => $"Move {Name} up";
    public string MoveDownName => $"Move {Name} down";
    public string RenameName => $"Rename {Name}";
    public string RenameBoxName => $"New name for {Name}";
    public string NewItemName => $"New item in {Name}";
    public string EveryDayName => $"Repeat the new item in {Name} every day";
    public string AddItemName => $"Add item to {Name}";
    public string DeleteName => $"Delete the section {Name}";
    public string ConfirmDeleteName => $"Yes, delete the section {Name}";
    public string KeepName => $"Keep the section {Name}";
    public string ReplacementBoxName => IsReal ? $"Name of the new section for the items of {Name}" : "Name of the new section for the items without a section";
    public string ReplaceText => IsReal ? "Move and delete" : "Move";
    public string ReplaceName => IsReal ? $"Move the items of {Name} to the new section and delete {Name}" : "Move the items without a section to the new section";

    public void Toggle() => _list.SetCollapsed(this, !IsCollapsed);

    public void MoveUp() => _list.Move(this, up: true);

    public void MoveDown() => _list.Move(this, up: false);

    public void StartRename()
    {
        RenameText = Name;
        IsRenaming = true;
    }

    /// <summary>Saves the typed name. A blank name is not saved and the text box stays open.</summary>
    public void CommitRename() => _list.Rename(this);

    public void CancelRename() => IsRenaming = false;

    /// <summary>Adds the typed item, as a routine item when the "every day" box is checked.</summary>
    public void AddItem() => _list.AddItem(this);

    /// <summary>Asks before the section is deleted. Nothing is deleted yet.</summary>
    public void AskDelete()
    {
        ReplacementName = "";
        IsAskingDelete = true;
    }

    public void KeepSection() => IsAskingDelete = false;

    /// <summary>Deletes the section when it keeps no items. One that keeps items stays, and the question goes on to ask where they go.</summary>
    public void Delete() => _list.DeleteSection(this, moveItemsTo: null);

    /// <summary>Moves the items to a new section with the typed name and deletes this one. A blank name changes nothing.</summary>
    public void Replace() => _list.ReplaceSection(this);

    internal void MoveItemsTo(MoveTargetViewModel target) => _list.DeleteSection(this, target.Id);

    /// <param name="section">The section as today's list has it.</param>
    /// <param name="isFirst">No section is above it.</param>
    /// <param name="isLast">No section is below it.</param>
    /// <param name="isCollapsed">This computer shows it collapsed.</param>
    /// <param name="keptCount">The items it keeps on any day, which can be more than today's list shows.</param>
    /// <param name="others">The other sections, in the order of the list.</param>
    internal void Update(DaySection section, bool isFirst, bool isLast, bool isCollapsed, int keptCount, IReadOnlyList<DaySection> others)
    {
        Name = section.Name;
        _keptCount = keptCount;
        Rows.Reconcile(Targets, others, (row, other) => row.Id == other.Id, other => new MoveTargetViewModel(this, other.Id), (row, other) => row.Update(other.Name));
        IsCollapsed = isCollapsed;
        CanMoveUp = !isFirst;
        CanMoveDown = !isLast;
        Rows.Reconcile(Items, section.Items, (row, item) => row.Kind == item.Kind && row.Id == item.Id, item => new ItemViewModel(_list, item, canChange: !IsNotArrived), (row, item) => row.Update(item));
        _doneCount = section.DoneCount;
        Changed(nameof(CountText));
        Changed(nameof(ToggleName));
        Changed(nameof(MoveUpName));
        Changed(nameof(MoveDownName));
        Changed(nameof(RenameName));
        Changed(nameof(RenameBoxName));
        Changed(nameof(NewItemName));
        Changed(nameof(EveryDayName));
        Changed(nameof(AddItemName));
        Changed(nameof(DeleteName));
        Changed(nameof(ConfirmDeleteName));
        Changed(nameof(KeepName));
        Changed(nameof(ReplacementBoxName));
        Changed(nameof(ReplaceName));
        Changed(nameof(CanDeleteAtOnce));
        Changed(nameof(NeedsNewSection));
        Changed(nameof(OffersTargets));
        Changed(nameof(HasAnswerButtons));
        Changed(nameof(DeleteQuestion));
        Changed(nameof(NotArrivedText));
    }
}

/// <summary>One of the other sections in a section's delete question: the button that moves the items there.</summary>
public sealed class MoveTargetViewModel : ObservableObject
{
    private readonly SectionViewModel _from;
    private string _name = "";

    internal MoveTargetViewModel(SectionViewModel from, Guid id)
    {
        _from = from;
        Id = id;
    }

    public Guid Id { get; }

    public string Text => $"Move to {_name}";

    public string SpokenName => _from.IsReal
        ? $"Move the items of {_from.Name} to {_name} and delete {_from.Name}"
        : $"Move the items without a section to {_name}";

    /// <summary>Moves the items to this section and, unless they had none, deletes the one they were in.</summary>
    public void Choose() => _from.MoveItemsTo(this);

    internal void Update(string name)
    {
        _name = name;
        Changed(nameof(Text));
        Changed(nameof(SpokenName));
    }
}
