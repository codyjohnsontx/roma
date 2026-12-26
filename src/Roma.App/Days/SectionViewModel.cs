using System.Collections.ObjectModel;
using System.Globalization;
using Roma.Core.Days;

namespace Roma.App.Days;

/// <summary>One section box of the day list: its header, its items and its add row.</summary>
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

    internal SectionViewModel(DayListViewModel list, Guid id)
    {
        _list = list;
        Id = id;
    }

    public Guid Id { get; }
    public ObservableCollection<ItemViewModel> Items { get; } = [];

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

    internal void Update(DaySection section, bool isFirst, bool isLast, bool isCollapsed)
    {
        Name = section.Name;
        IsCollapsed = isCollapsed;
        CanMoveUp = !isFirst;
        CanMoveDown = !isLast;
        Rows.Reconcile(Items, section.Items, (row, item) => row.Kind == item.Kind && row.Id == item.Id, item => new ItemViewModel(_list, item), (row, item) => row.Update(item));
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
    }
}
