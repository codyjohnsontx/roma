using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Core.Tests;

public class SyncMergeTests
{
    private static readonly DateTime Nine = new(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Item = Guid.Parse("11111111-0000-0000-0000-000000000000");
    private static readonly Guid Laptop = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000000");
    private static readonly Guid Desktop = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000000");
    private static readonly Guid Work = Guid.NewGuid();

    private static SyncRow Row(string table, Guid device, DateTime at, params (string Name, object? Value)[] fields) =>
        new(SyncTable.All[table], Item, fields.ToDictionary(f => f.Name, f => new FieldChange(f.Value, at, device)));

    private static SyncRow Change(Guid device, DateTime at, params (string Name, object? Value)[] fields) =>
        Row("OneOffItem", device, at, fields);

    private static SyncRow New(Guid device, DateTime at, string title = "Call") => Change(
        device, at, ("SectionId", Work), ("Title", title), ("SortOrder", 1), ("Day", new DateOnly(2026, 12, 24)));

    private static void Same(SyncRow expected, SyncRow actual) =>
        Assert.Equal(expected.Fields.OrderBy(f => f.Key, StringComparer.Ordinal), actual.Fields.OrderBy(f => f.Key, StringComparer.Ordinal));

    [Fact]
    public void Edits_to_different_fields_are_both_kept()
    {
        var made = New(Laptop, Nine);

        var merged = SyncMerge.Merge(
            SyncMerge.Merge(made, Change(Laptop, Nine.AddMinutes(1), ("Title", "Call the bank"))),
            Change(Desktop, Nine.AddMinutes(2), ("DoneOn", new DateOnly(2026, 12, 25))));

        var row = Assert.IsType<OneOffItem>(merged.ToRow());
        Assert.Equal(("Call the bank", new DateOnly(2026, 12, 25), 1), (row.Title, row.DoneOn, row.SortOrder));
        Assert.Equal(Desktop, merged.DeviceId);
    }

    [Fact]
    public void The_later_change_to_a_field_wins_and_the_device_id_breaks_a_tie()
    {
        var early = New(Desktop, Nine, "early");
        var late = New(Laptop, Nine.AddTicks(1), "late");
        Same(late, SyncMerge.Merge(early, late));
        Same(late, SyncMerge.Merge(late, early));

        var tie = New(Laptop, Nine, "tie");
        Same(early, SyncMerge.Merge(early, tie));
        Same(early, SyncMerge.Merge(tie, early));
    }

    [Fact]
    public void A_deleted_row_stays_deleted_whether_the_other_edit_was_earlier_or_later()
    {
        var made = New(Laptop, Nine);
        var deleted = Change(Laptop, Nine.AddMinutes(2), (SyncTable.IsDeleted, true));

        foreach (var minute in new[] { 1, 3 })
        {
            var edit = Change(Desktop, Nine.AddMinutes(minute), ("Title", "Edited"));
            var merged = SyncMerge.Merge(SyncMerge.Merge(made, edit), deleted);
            Assert.True(merged.IsDeleted);
            Same(merged, SyncMerge.Merge(SyncMerge.Merge(made, deleted), edit));
        }
    }

    [Fact]
    public void Nothing_new_gives_back_the_stored_row_itself()
    {
        var stored = New(Laptop, Nine);

        Assert.Same(stored, SyncMerge.Merge(stored, New(Laptop, Nine)));
        Assert.Same(stored, SyncMerge.Merge(stored, New(Desktop, Nine.AddDays(-1), "older")));
    }

    [Fact]
    public void A_time_entry_that_is_there_never_changes()
    {
        var stored = Row("TimeEntry", Laptop, Nine, ("Seconds", 60));

        Assert.Same(stored, SyncMerge.Merge(stored, Row("TimeEntry", Laptop, Nine.AddDays(1), ("Seconds", 9000))));
    }

    /// <summary>
    /// The server and the app each get the same changes in their own order, in their own batches, and some of them twice.
    /// Few devices, times and values make ties common, also between changes that differ only in the value.
    /// </summary>
    [Fact]
    public void Any_order_of_the_same_changes_gives_the_same_row_on_both_sides()
    {
        var random = new Random(18);
        var devices = new[] { Laptop, Desktop, Guid.Parse("cccccccc-0000-0000-0000-000000000000") };
        (string, Func<object?>)[] values =
        [
            ("Title", () => $"title {random.Next(3)}"),
            ("SortOrder", () => random.Next(3)),
            ("DoneOn", () => random.Next(3) is var day and > 0 ? new DateOnly(2026, 12, day) : null),
            ("TimerSetup", () => random.Next(3) is var minutes and > 0 ? TimerSetup.Countdown(minutes) : null),
            (SyncTable.IsDeleted, () => true),
        ];

        for (var round = 0; round < 2000; round++)
        {
            var changes = Enumerable.Range(0, 8).Select(_ => Change(
                devices[random.Next(devices.Length)],
                Nine.AddTicks(random.Next(4)),
                [.. random.GetItems(values, 2).DistinctBy(v => v.Item1).Select(v => (v.Item1, v.Item2()))])).ToArray();

            Same(Side(), Side());

            SyncRow Side()
            {
                var arrived = changes.Concat(random.GetItems(changes, 3)).ToArray();
                random.Shuffle(arrived);
                return arrived.Chunk(random.Next(1, 5))
                    .Select(batch => batch.Aggregate((a, b) => SyncMerge.Merge(a, b)))
                    .Aggregate((a, b) => SyncMerge.Merge(a, b));
            }
        }
    }

    [Fact]
    public void Two_different_rows_are_not_merged() =>
        Assert.Throws<ArgumentException>(() => SyncMerge.Merge(New(Laptop, Nine), New(Laptop, Nine) with { Id = Guid.NewGuid() }));

    [Theory]
    [InlineData(TimerRunState.Running, 0, -1, true)]
    // The first focus phase ended a minute ago. 5 + 25 + 5 + 25 minutes follow it.
    [InlineData(TimerRunState.Running, 0, 1, true)]
    [InlineData(TimerRunState.Running, 0, 59, true)]
    [InlineData(TimerRunState.Running, 0, 60, false)]
    // 25 + 5 + 25 minutes follow the first break.
    [InlineData(TimerRunState.Running, 1, 54, true)]
    [InlineData(TimerRunState.Running, 1, 55, false)]
    [InlineData(TimerRunState.Running, 4, -1, true)]
    [InlineData(TimerRunState.Running, 4, 0, false)]
    [InlineData(TimerRunState.Paused, 0, -1, false)]
    [InlineData(TimerRunState.Stopped, 0, -1, false)]
    [InlineData(TimerRunState.Finished, 4, -1, false)]
    public void A_timer_runs_until_its_last_phase_has_ended(TimerRunState state, int phase, int minutesSincePhaseEnd, bool running)
    {
        var run = new TimerRun
        {
            Id = Item, ItemId = Work, ItemKind = ItemKind.OneOff, DeviceId = Laptop, Setup = TimerSetup.FocusRounds(25, 5, 3),
            StartedAtUtc = Nine, PhaseIndex = phase, PhaseEndsAtUtc = Nine, State = state,
        };

        Assert.Equal(running, RunningTimer.IsRunning(run, Nine.AddMinutes(minutesSincePhaseEnd)));
    }
}
