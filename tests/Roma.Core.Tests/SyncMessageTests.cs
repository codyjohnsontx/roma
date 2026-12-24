using System.Text.Json;
using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Core.Tests;

public class SyncMessageTests
{
    private static readonly DateTime Nine = new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc).AddTicks(1234567);
    private static readonly Guid Laptop = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 24);

    public static TheoryData<object> Rows =>
    [
        new Section { Id = Guid.NewGuid(), Name = "Work \"1\" é 🎸", SortOrder = -1 },
        new RoutineItem
        {
            Id = Guid.NewGuid(), SectionId = Guid.NewGuid(), Title = "Guitar", SortOrder = 2,
            TimerSetup = TimerSetup.FocusRounds(25, 5), StartsOn = Today, EndsOn = Today,
        },
        new RoutineCheck { Id = Guid.NewGuid(), RoutineItemId = Guid.NewGuid(), Day = Today, IsDone = true, DoneAtUtc = Nine.AddTicks(-7) },
        new OneOffItem { Id = Guid.NewGuid(), SectionId = Guid.NewGuid(), Title = "Call", SortOrder = 0, Day = Today },
        new TimerRun
        {
            Id = Guid.NewGuid(), ItemId = Guid.NewGuid(), ItemKind = ItemKind.OneOff, DeviceId = Laptop, Setup = TimerSetup.Countdown(30),
            StartedAtUtc = Nine.AddTicks(-7), PhaseIndex = 0, PhaseEndsAtUtc = Nine.AddTicks(-7), State = TimerRunState.Paused,
        },
        new TimeEntry
        {
            Id = Guid.NewGuid(), ItemId = Guid.NewGuid(), ItemKind = ItemKind.Routine, Day = Today, StartedAtUtc = Nine.AddTicks(-7),
            EndedAtUtc = Nine.AddTicks(-7), Seconds = 60, DeviceId = Laptop, Finished = false,
        },
    ];

    private static SyncRow Parse(string json) => JsonSerializer.Deserialize<RowMessage>(json, SyncJson.Options)!.ToSyncRow();

    private static string Json(string table, string field, string value, string at = "2026-12-24T09:00:00Z") =>
        $$$$"""{"table":"{{{{table}}}}","id":"{{{{Guid.NewGuid()}}}}","fields":{"{{{{field}}}}":{"value":{{{{value}}}},"changedAtUtc":"{{{{at}}}}","deviceId":"{{{{Laptop}}}}"}}}""";

    [Theory]
    [MemberData(nameof(Rows))]
    public void Every_kind_of_row_survives_the_trip(object row)
    {
        var table = SyncTable.All[row.GetType().Name];
        // Without the empty fields, which have no change to send.
        var fields = row.GetType().GetProperties()
            .Where(p => table.Fields.ContainsKey(p.Name) && p.GetValue(row) is not (null or false)).Select(p => p.Name).ToList();
        var sent = SyncRow.From(
            row, (Guid)row.GetType().GetProperty("Id")!.GetValue(row)!, false,
            fields.ToDictionary(f => f, _ => Nine), fields.ToDictionary(f => f, _ => Laptop));

        var got = Parse(JsonSerializer.Serialize(RowMessage.From(sent, 7), SyncJson.Options));

        Assert.Equal(row, got.ToRow());
        Assert.Equal(sent.Fields, got.Fields);
        Assert.False(got.IsDeleted);
    }

    [Fact]
    public void A_time_is_cut_to_a_whole_microsecond_and_a_change_time_is_not()
    {
        var change = new FieldChange(Nine, Nine, Laptop);

        Assert.Equal(Nine.AddTicks(-7), change.Value);
        Assert.Equal(Nine, change.ChangedAtUtc);
    }

    [Theory]
    [InlineData("Nothing", "Title", "\"x\"", SyncErrors.UnknownField)]
    [InlineData("section", "Name", "\"x\"", SyncErrors.UnknownField)]
    [InlineData("Section", "name", "\"x\"", SyncErrors.UnknownField)]
    [InlineData("Section", "Id", "\"x\"", SyncErrors.UnknownField)]
    [InlineData("Section", "UserId", "\"x\"", SyncErrors.UnknownField)]
    [InlineData("TimerRun", "DeviceId", "\"x\"", SyncErrors.UnknownField)]
    [InlineData("TimeEntry", "IsDeleted", "true", SyncErrors.UnknownField)]
    [InlineData("Section", "IsDeleted", "false", SyncErrors.InvalidValue)]
    [InlineData("Section", "Name", "null", SyncErrors.InvalidValue)]
    [InlineData("Section", "Name", "5", SyncErrors.InvalidValue)]
    [InlineData("Section", "Name", "\"a\\u0000b\"", SyncErrors.InvalidValue)]
    [InlineData("Section", "Name", "\"\\ud800\"", SyncErrors.InvalidValue)]
    [InlineData("Section", "SortOrder", "\"1\"", SyncErrors.InvalidValue)]
    [InlineData("Section", "SortOrder", "3000000000", SyncErrors.InvalidValue)]
    [InlineData("OneOffItem", "Day", "\"2026-02-30\"", SyncErrors.InvalidValue)]
    [InlineData("RoutineCheck", "DoneAtUtc", "\"2026-12-24T09:00:00\"", SyncErrors.InvalidValue)]
    [InlineData("RoutineCheck", "DoneAtUtc", "\"2026-12-24T09:00:00+02:00\"", SyncErrors.InvalidValue)]
    [InlineData("TimerRun", "State", "\"Sleeping\"", SyncErrors.InvalidValue)]
    [InlineData("TimerRun", "State", "0", SyncErrors.InvalidValue)]
    [InlineData("TimerRun", "Setup", "null", SyncErrors.InvalidValue)]
    [InlineData("OneOffItem", "TimerSetup", """{"kind":"Countdown","focusMinutes":601,"breakMinutes":0,"rounds":1}""", SyncErrors.InvalidValue)]
    [InlineData("OneOffItem", "TimerSetup", """{"kind":"Countdown","focusMinutes":30,"breakMinutes":5,"rounds":1}""", SyncErrors.InvalidValue)]
    [InlineData("OneOffItem", "TimerSetup", """{"kind":"Rounds","focusMinutes":25,"breakMinutes":5}""", SyncErrors.InvalidValue)]
    public void A_name_or_value_that_does_not_fit_is_refused_by_name(string table, string field, string value, string error)
    {
        var refused = Assert.Throws<SyncException>(() => Parse(Json(table, field, value))).Error;

        Assert.Equal((error, table, field), (refused.Error, refused.Table, refused.Field ?? field));
    }

    [Fact]
    public void A_change_time_must_be_in_utc_and_a_text_has_a_limit()
    {
        Assert.Equal(SyncErrors.InvalidValue, Assert.Throws<SyncException>(() => Parse(Json("Section", "SortOrder", "1", "2026-12-24T09:00:00"))).Error.Error);

        var longest = new string('a', SyncJson.MaxTextLength);
        Assert.Equal(longest, Parse(Json("Section", "Name", $"\"{longest}\"")).Fields["Name"].Value);
        Assert.Equal(SyncErrors.InvalidValue, Assert.Throws<SyncException>(() => Parse(Json("Section", "Name", $"\"{longest}a\""))).Error.Error);
    }
}
