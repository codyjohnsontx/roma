using Roma.Core.Timers;

namespace Roma.Core.Days;

/// <summary>
/// The day rules over sections, routine items, routine checks and one-off items.
/// A day's list is computed from these rows, so a new day needs no job: asking for today after
/// the day starts (<see cref="DayClock.DayStartsAt"/>) shows fresh routine items and carries
/// unfinished one-off items over.
/// Only today can be changed by hand; past and future days are read-only. Sections are shared by every day.
/// An item whose section is not there, which only sync can bring about, is still on its days: see <see cref="NoSection"/>
/// and <see cref="SectionNotArrived"/>.
/// </summary>
public sealed partial class Checklist
{
    /// <summary>
    /// The id a day's list gives to the place of the items whose section is deleted. Two computers
    /// can make such items when one deletes a section while the other, offline, still puts items into it.
    /// It is no section: nothing can be added there, and <see cref="DeleteSection"/> moves its items into a real one.
    /// </summary>
    public static readonly Guid NoSection = Guid.Empty;

    /// <summary>The name a day's list shows over those items.</summary>
    public const string NoSectionName = "No section";

    /// <summary>
    /// The id a day's list gives to the place of the items whose section is not stored here, deleted or not. A sync that
    /// was cut off between two pages can leave such items. Their section may well exist, so they cannot be moved:
    /// they are in it as soon as it arrives.
    /// </summary>
    public static readonly Guid SectionNotArrived = Guid.AllBitsSet;

    /// <summary>The name a day's list shows over those items.</summary>
    public const string SectionNotArrivedName = "Section not arrived yet";

    private readonly List<Section> _sections;
    private readonly HashSet<Guid> _deletedSections;
    private readonly List<RoutineItem> _routineItems;
    private readonly Dictionary<Guid, RoutineCheck> _routineChecks;
    private readonly List<OneOffItem> _oneOffItems;

    public Checklist(TimeProvider time)
        : this(time, [], [], [], [])
    {
    }

    public Checklist(
        TimeProvider time,
        IEnumerable<Section> sections,
        IEnumerable<RoutineItem> routineItems,
        IEnumerable<RoutineCheck> routineChecks,
        IEnumerable<OneOffItem> oneOffItems,
        IEnumerable<TimeEntry>? timeEntries = null,
        IEnumerable<Guid>? deletedSections = null)
    {
        Clock = new DayClock(time);
        _sections = [.. sections];
        _deletedSections = [.. deletedSections ?? []];
        _routineItems = [.. routineItems];
        _routineChecks = routineChecks.ToDictionary(c => c.Id);
        _oneOffItems = [.. oneOffItems];
        foreach (var entry in timeEntries ?? [])
        {
            AddTimeEntry(entry);
        }
    }

    public DayClock Clock { get; }
    public DateOnly Today => Clock.Today;

    public IReadOnlyList<Section> Sections => _sections;
    public IReadOnlyList<RoutineItem> RoutineItems => _routineItems;
    public IReadOnlyCollection<RoutineCheck> RoutineChecks => _routineChecks.Values;
    public IReadOnlyList<OneOffItem> OneOffItems => _oneOffItems;

    public bool IsReadOnly(DateOnly day) => day != Today;

    public DayList GetToday() => GetDay(Today);

    public DayList GetDay(DateOnly day) => BuildDay(day, withStreaks: true);

    // The streaks are left out for the summaries of the past days, which do not show them.
    private DayList BuildDay(DateOnly day, bool withStreaks)
    {
        var sections = OrderedSections()
            .Select(section => new DaySection(section.Id, section.Name, ItemsOn(day, section.Id, withStreaks)))
            .ToList();
        if (ItemsOn(day, SectionNotArrived, withStreaks) is { Count: > 0 } waiting)
        {
            sections.Insert(0, new DaySection(SectionNotArrived, SectionNotArrivedName, waiting));
        }

        // First, because these items wait for the person to say where they belong.
        if (ItemsOn(day, NoSection, withStreaks) is { Count: > 0 } withoutSection)
        {
            sections.Insert(0, new DaySection(NoSection, NoSectionName, withoutSection));
        }

        return new DayList(day, IsReadOnly(day), sections);
    }

    public Section AddSection(string name)
    {
        var section = new Section
        {
            Id = NewId(),
            Name = CheckName(name, nameof(name)),
            SortOrder = NextSectionSortOrder(),
        };
        _sections.Add(section);
        return section;
    }

    public void RenameSection(Guid sectionId, string name)
    {
        var index = SectionIndex(sectionId);
        _sections[index] = _sections[index] with { Name = CheckName(name, nameof(name)) };
    }

    /// <summary>
    /// How many items the section keeps, on any day: also the ones that today's list does not show,
    /// because they were done on an earlier day, were taken off today or have stopped repeating.
    /// </summary>
    public int CountItems(Guid sectionId) =>
        _routineItems.Count(i => IsIn(i.SectionId, sectionId)) + _oneOffItems.Count(i => IsIn(i.SectionId, sectionId));

    /// <summary>
    /// Deletes a section. The items it keeps, on every day, go to <paramref name="moveItemsTo"/>: after the items
    /// already there and in the order they had. Nothing else about them changes, so their checks, logged time,
    /// timer setup and days stay, and a timer that runs on one of them goes on.
    /// For <see cref="NoSection"/> the items are moved and nothing is deleted.
    /// </summary>
    /// <param name="sectionId">The section to delete.</param>
    /// <param name="moveItemsTo">Another section. It can be left out only when the section keeps no items.</param>
    /// <exception cref="InvalidOperationException">The section keeps items and no section was given for them. Nothing changed.</exception>
    public void DeleteSection(Guid sectionId, Guid? moveItemsTo = null)
    {
        var index = sectionId == NoSection ? -1 : SectionIndex(sectionId);
        if (CountItems(sectionId) > 0)
        {
            if (moveItemsTo is not { } target)
            {
                throw new InvalidOperationException($"Section {sectionId} still keeps items, which need another section.");
            }

            if (target == sectionId)
            {
                throw new ArgumentException("The items need another section than the one that is deleted.", nameof(moveItemsTo));
            }

            MoveItems(sectionId, CheckSection(target));
        }

        if (index >= 0)
        {
            _sections.RemoveAt(index);
            _deletedSections.Add(sectionId);
        }
    }

    /// <summary>
    /// Deletes a section and puts a new one in its place, which takes its items as in <see cref="DeleteSection"/>.
    /// It is how a section with items is deleted when there is no other one. For <see cref="NoSection"/> the new
    /// section comes last.
    /// </summary>
    public Section ReplaceSection(Guid sectionId, string name)
    {
        var section = new Section
        {
            Id = NewId(),
            Name = CheckName(name, nameof(name)),
            SortOrder = sectionId == NoSection ? NextSectionSortOrder() : _sections[SectionIndex(sectionId)].SortOrder,
        };
        _sections.Add(section);
        DeleteSection(sectionId, section.Id);
        return section;
    }

    /// <summary>Moves a section one place up. Returns false when it is already first.</summary>
    public bool MoveSectionUp(Guid sectionId) => MoveSection(sectionId, -1);

    /// <summary>Moves a section one place down. Returns false when it is already last.</summary>
    public bool MoveSectionDown(Guid sectionId) => MoveSection(sectionId, +1);

    /// <summary>Adds an item that repeats every day from <paramref name="day"/>.</summary>
    public RoutineItem AddRoutineItem(DateOnly day, Guid sectionId, string title, TimerSetup? timerSetup = null)
    {
        CheckEditable(day);
        var item = new RoutineItem
        {
            Id = NewId(),
            SectionId = CheckSection(sectionId),
            Title = CheckName(title, nameof(title)),
            SortOrder = NextItemSortOrder(sectionId),
            TimerSetup = timerSetup,
            StartsOn = day,
        };
        _routineItems.Add(item);
        return item;
    }

    /// <summary>Adds an item for <paramref name="day"/> only; it carries over until done.</summary>
    public OneOffItem AddOneOffItem(DateOnly day, Guid sectionId, string title, TimerSetup? timerSetup = null)
    {
        CheckEditable(day);
        var item = new OneOffItem
        {
            Id = NewId(),
            SectionId = CheckSection(sectionId),
            Title = CheckName(title, nameof(title)),
            SortOrder = NextItemSortOrder(sectionId),
            TimerSetup = timerSetup,
            Day = day,
        };
        _oneOffItems.Add(item);
        return item;
    }

    public void SetDone(DateOnly day, ItemKind kind, Guid itemId, bool done)
    {
        CheckEditable(day);
        if (kind == ItemKind.Routine)
        {
            var item = VisibleRoutineItem(day, itemId);
            var check = CheckFor(item.Id, day);
            _routineChecks[check.Id] = check with { IsDone = done, DoneAtUtc = done ? Clock.UtcNow : null };
        }
        else
        {
            var index = VisibleOneOffIndex(day, itemId);
            _oneOffItems[index] = _oneOffItems[index] with { DoneOn = done ? day : null };
        }
    }

    /// <summary>Deletes a one-off item. It goes from every day, including the days it was carried over.</summary>
    public void DeleteOneOffItem(DateOnly day, Guid itemId)
    {
        CheckEditable(day);
        _oneOffItems.RemoveAt(VisibleOneOffIndex(day, itemId));
    }

    /// <summary>Removes a routine item from <paramref name="day"/> only. It still repeats on later days.</summary>
    public void RemoveRoutineItemFromDay(DateOnly day, Guid itemId)
    {
        CheckEditable(day);
        var item = VisibleRoutineItem(day, itemId);
        var check = CheckFor(item.Id, day);
        _routineChecks[check.Id] = check with { IsRemoved = true };
    }

    /// <summary>
    /// Stops a routine item repeating from <paramref name="day"/> on. Earlier days keep showing it.
    /// An item that started on that day has no earlier days, so it no longer shows on any day.
    /// </summary>
    public void StopRepeating(DateOnly day, Guid itemId)
    {
        CheckEditable(day);
        var item = VisibleRoutineItem(day, itemId);
        _routineItems[_routineItems.IndexOf(item)] = item with { EndsOn = day.AddDays(-1) };
    }

    /// <summary>Saves the timer setup an item remembers, or clears it with null.</summary>
    public void SetTimerSetup(DateOnly day, ItemKind kind, Guid itemId, TimerSetup? timerSetup)
    {
        CheckEditable(day);
        SaveTimerSetup(day, kind, itemId, timerSetup);
    }

    /// <summary>Saves the setup of an item on <paramref name="day"/>, which the caller knows is today. Returns the changed row.</summary>
    internal object SaveTimerSetup(DateOnly day, ItemKind kind, Guid itemId, TimerSetup? timerSetup)
    {
        if (kind == ItemKind.Routine)
        {
            var item = VisibleRoutineItem(day, itemId);
            return _routineItems[_routineItems.IndexOf(item)] = item with { TimerSetup = timerSetup };
        }

        var index = VisibleOneOffIndex(day, itemId);
        return _oneOffItems[index] = _oneOffItems[index] with { TimerSetup = timerSetup };
    }

    /// <summary>
    /// Checks an item off on <paramref name="day"/>, the day its timer was started on. That day can already be past
    /// when the timer ran across the start of a day or Roma notices late; this is the only write to a past day.
    /// Returns the changed row, or null when the item is already done or is not on that day any more.
    /// </summary>
    internal object? CheckOffFinished(DateOnly day, ItemKind kind, Guid itemId, DateTime finishedAtUtc)
    {
        if (kind == ItemKind.Routine)
        {
            var check = CheckFor(itemId, day);
            if (check.IsDone || !_routineItems.Any(i => i.Id == itemId && IsRoutineVisible(i, day)))
            {
                return null;
            }

            return _routineChecks[check.Id] = check with { IsDone = true, DoneAtUtc = finishedAtUtc };
        }

        var index = _oneOffItems.FindIndex(i => i.Id == itemId && i.DoneOn is null && i.ShowsOn(day));
        return index < 0 ? null : _oneOffItems[index] = _oneOffItems[index] with { DoneOn = day };
    }

    private List<DayItem> ItemsOn(DateOnly day, Guid sectionId, bool withStreaks)
    {
        var routine = _routineItems
            .Where(i => IsIn(i.SectionId, sectionId) && IsRoutineVisible(i, day))
            .Select(i => new DayItem(ItemKind.Routine, i.Id, i.Title, i.SortOrder, IsRoutineDone(i, day), i.TimerSetup, 0)
            {
                LoggedSeconds = LoggedOn(ItemKind.Routine, i.Id, day),
                Streak = withStreaks ? StreakOn(i, day) : null,
            });
        var oneOff = _oneOffItems
            .Where(i => IsIn(i.SectionId, sectionId) && i.ShowsOn(day))
            .Select(i => new DayItem(ItemKind.OneOff, i.Id, i.Title, i.SortOrder, i.DoneOn == day, i.TimerSetup, day.DayNumber - i.Day.DayNumber)
            {
                LoggedSeconds = LoggedOn(ItemKind.OneOff, i.Id, day),
            });
        return [.. routine.Concat(oneOff).OrderBy(i => i.SortOrder).ThenBy(i => i.Kind).ThenBy(i => i.Id)];
    }

    private bool IsRoutineVisible(RoutineItem item, DateOnly day) =>
        item.RepeatsOn(day) && CheckOn(item.Id, day)?.IsRemoved != true;

    private RoutineCheck? CheckOn(Guid routineItemId, DateOnly day) =>
        _routineChecks.GetValueOrDefault(RoutineCheck.IdFor(routineItemId, day));

    private RoutineCheck CheckFor(Guid routineItemId, DateOnly day) =>
        CheckOn(routineItemId, day) ?? new RoutineCheck { Id = RoutineCheck.IdFor(routineItemId, day), RoutineItemId = routineItemId, Day = day };

    private RoutineItem VisibleRoutineItem(DateOnly day, Guid itemId) =>
        _routineItems.FirstOrDefault(i => i.Id == itemId && IsRoutineVisible(i, day))
        ?? throw new InvalidOperationException($"Routine item {itemId} is not on {day:yyyy-MM-dd}.");

    private int VisibleOneOffIndex(DateOnly day, Guid itemId)
    {
        var index = _oneOffItems.FindIndex(i => i.Id == itemId && i.ShowsOn(day));
        return index >= 0 ? index : throw new InvalidOperationException($"One-off item {itemId} is not on {day:yyyy-MM-dd}.");
    }

    private IEnumerable<Section> OrderedSections() =>
        _sections.OrderBy(s => s.SortOrder).ThenBy(s => s.Name, StringComparer.Ordinal).ThenBy(s => s.Id);

    private bool MoveSection(Guid sectionId, int step)
    {
        var ordered = OrderedSections().ToList();
        var from = ordered.FindIndex(s => s.Id == sectionId);
        CheckFound(from, sectionId);
        var to = from + step;
        if (to < 0 || to >= ordered.Count)
        {
            return false;
        }

        (ordered[from], ordered[to]) = (ordered[to], ordered[from]);
        // Renumber in order so sections that share a sort order (added on two computers) still move.
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].SortOrder != i)
            {
                _sections[SectionIndex(ordered[i].Id)] = ordered[i] with { SortOrder = i };
            }
        }

        return true;
    }

    private int NextSectionSortOrder() => _sections.Count == 0 ? 0 : _sections.Max(s => s.SortOrder) + 1;

    /// <summary>
    /// Whether an item with this section id is kept in the section, or for <see cref="NoSection"/> in a deleted one,
    /// or for <see cref="SectionNotArrived"/> in one that is not stored here.
    /// </summary>
    private bool IsIn(Guid itemSectionId, Guid sectionId) =>
        sectionId == NoSection || sectionId == SectionNotArrived
            ? _deletedSections.Contains(itemSectionId) == (sectionId == NoSection) && _sections.All(s => s.Id != itemSectionId)
            : itemSectionId == sectionId;

    private void MoveItems(Guid from, Guid to)
    {
        var next = NextItemSortOrder(to);
        // The order a day's list shows them in, which also separates items that share a sort order.
        var moving = _routineItems.Where(i => IsIn(i.SectionId, from)).Select(i => (Kind: ItemKind.Routine, i.Id, i.SortOrder))
            .Concat(_oneOffItems.Where(i => IsIn(i.SectionId, from)).Select(i => (Kind: ItemKind.OneOff, i.Id, i.SortOrder)))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Kind).ThenBy(i => i.Id)
            .ToList();
        foreach (var (kind, id, _) in moving)
        {
            if (kind == ItemKind.Routine)
            {
                var index = _routineItems.FindIndex(i => i.Id == id);
                _routineItems[index] = _routineItems[index] with { SectionId = to, SortOrder = next++ };
            }
            else
            {
                var index = _oneOffItems.FindIndex(i => i.Id == id);
                _oneOffItems[index] = _oneOffItems[index] with { SectionId = to, SortOrder = next++ };
            }
        }
    }

    private int NextItemSortOrder(Guid sectionId)
    {
        var orders = _routineItems.Where(i => i.SectionId == sectionId).Select(i => i.SortOrder)
            .Concat(_oneOffItems.Where(i => i.SectionId == sectionId).Select(i => i.SortOrder))
            .ToList();
        return orders.Count == 0 ? 0 : orders.Max() + 1;
    }

    private void CheckEditable(DateOnly day)
    {
        if (IsReadOnly(day))
        {
            throw new DayIsReadOnlyException(day);
        }
    }

    private int SectionIndex(Guid sectionId)
    {
        var index = _sections.FindIndex(s => s.Id == sectionId);
        CheckFound(index, sectionId);
        return index;
    }

    private Guid CheckSection(Guid sectionId)
    {
        SectionIndex(sectionId);
        return sectionId;
    }

    private static void CheckFound(int index, Guid id)
    {
        if (index < 0)
        {
            throw new KeyNotFoundException($"No row with id {id}.");
        }
    }

    private static string CheckName(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        return value.Trim();
    }

    private Guid NewId() => Guid.CreateVersion7(Clock.Time.GetUtcNow());
}
