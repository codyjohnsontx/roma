using System.Net;
using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Roma.Data;
using Xunit;

namespace Roma.Server.Tests;

/// <summary>What happens to changes made on two or more devices.</summary>
public class SyncConflictTests : SyncTest
{
    [Fact]
    public async Task Edits_made_offline_on_two_devices_end_the_same_on_both()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        var item = laptop.NewItem("Call").Id;
        var both = laptop.NewItem("Same field").Id;
        await laptop.PushAll();
        await desktop.Pull();
        SameRows(laptop, desktop);

        // Offline: different fields of one item, and the same field of the other, where the later edit is pushed first.
        laptop.Change("OneOffItem", item, Start.AddMinutes(1), ("Title", "Call the bank"));
        desktop.Change("OneOffItem", item, Start.AddMinutes(2), ("DoneOn", Today), ("TimerSetup", TimerSetup.FocusRounds(25, 5)));
        laptop.Change("OneOffItem", both, Start.AddMinutes(3), ("Title", "earlier"));
        desktop.Change("OneOffItem", both, Start.AddMinutes(4), ("Title", "later"));
        await desktop.PushAll();
        await laptop.PushAll();
        await desktop.Pull();
        await laptop.Pull();

        SameRows(laptop, desktop);
        var row = laptop.Row<OneOffItem>(item);
        Assert.Equal(("Call the bank", Today, TimerSetup.FocusRounds(25, 5)), (row.Title, row.DoneOn, row.TimerSetup));
        Assert.Equal("later", laptop.Row<OneOffItem>(both).Title);
    }

    [Fact]
    public async Task A_field_can_be_cleared_again()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        var item = laptop.NewItem("Call").Id;
        laptop.Change("OneOffItem", item, Start.AddMinutes(1), ("DoneOn", Today), ("TimerSetup", TimerSetup.Countdown(30)));
        await laptop.PushAll();
        await desktop.Pull();

        await desktop.Push(desktop.Change("OneOffItem", item, Start.AddMinutes(2), ("DoneOn", null), ("TimerSetup", null)));
        await laptop.Pull();

        Assert.Null(laptop.Row<OneOffItem>(item).DoneOn);
        Assert.Null(laptop.Row<OneOffItem>(item).TimerSetup);
        SameRows(laptop, desktop);
    }

    [Fact]
    public async Task Changes_at_the_same_moment_go_to_the_same_device_on_every_side()
    {
        var devices = new[] { await SignIn(), await SignIn(), await SignIn() };
        var item = devices[0].NewItem("Call").Id;
        await devices[0].PushAll();
        await devices[1].Pull();
        await devices[2].Pull();
        // The row's last writer is another device than the one that wins the tie.
        devices[0].Change("OneOffItem", item, Start.AddMinutes(9), ("SortOrder", 5));

        foreach (var device in devices)
        {
            device.Change("OneOffItem", item, Start.AddMinutes(1), ("Title", device.Id.ToString()));
            await device.PushAll();
        }

        foreach (var device in devices)
        {
            await device.Pull();
            Assert.Equal(devices.Max(d => d.Id).ToString(), device.Row<OneOffItem>(item).Title);
            SameRows(devices[0], device);
        }
    }

    [Fact]
    public async Task The_same_routine_check_made_on_two_devices_is_one_row_with_both_changes()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        var item = Guid.NewGuid();
        var id = RoutineCheck.IdFor(item, Today);
        laptop.Change("RoutineCheck", id, Start, ("RoutineItemId", item), ("Day", Today), ("IsDone", true), ("DoneAtUtc", Start));
        desktop.Change("RoutineCheck", id, Start.AddMinutes(1), ("RoutineItemId", item), ("Day", Today), ("IsRemoved", true));

        await laptop.PushAll();
        await desktop.PushAll();
        await laptop.Pull();
        await desktop.Pull();

        SameRows(laptop, desktop);
        var check = laptop.Row<RoutineCheck>(id);
        Assert.True(check.IsDone && check.IsRemoved);
    }

    [Fact]
    public async Task A_deleted_row_reaches_the_other_device_and_stays_deleted_after_its_edit()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        var item = laptop.NewItem("Call").Id;
        await laptop.PushAll();
        await desktop.Pull();

        laptop.Change("OneOffItem", item, Start.AddMinutes(1), (SyncTable.IsDeleted, true));
        await laptop.PushAll();
        desktop.Change("OneOffItem", item, Start.AddMinutes(2), ("Title", "Edited later"));
        await desktop.PushAll();
        await desktop.Pull();
        await laptop.Pull();

        Assert.True(laptop.Rows[item].IsDeleted);
        SameRows(laptop, desktop);
        await Use(async context => Assert.Empty(await context.Set<OneOffItem>().ToListAsync(Cancel)));
    }

    [Fact]
    public async Task Sending_a_push_again_changes_nothing()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        laptop.NewItem("Call");
        laptop.NewEntry();
        laptop.NewTimer();
        await laptop.PushAll();
        Assert.Equal(3, (await desktop.Pull()).Count);

        await laptop.PushAll();
        await laptop.Push([.. laptop.Rows.Values, .. laptop.Rows.Values]);

        Assert.Empty(await desktop.Pull());
        Assert.Equal(3, (await laptop.Pull()).Count);
    }

    [Fact]
    public async Task A_time_entry_is_only_ever_added()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        var entry = laptop.NewEntry(seconds: 60);
        await laptop.Push(entry);

        await laptop.Push(laptop.NewEntry(seconds: 9000, id: entry.Id));
        await desktop.Pull();

        Assert.Equal(60, desktop.Row<TimeEntry>(entry.Id).Seconds);
        await IsRefused(HttpStatusCode.BadRequest, SyncErrors.UnknownField, await laptop.Send(
            HttpMethod.Post, "/sync/push", laptop.Body(entry).Replace("\"Seconds\"", "\"IsDeleted\"")));
        await IsRefused(HttpStatusCode.Conflict, SyncErrors.OtherDevice, await desktop.TryPush(entry));
    }

    [Fact]
    public async Task Rows_that_point_at_a_missing_or_deleted_item_are_stored()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        var deleted = laptop.NewItem("Call").Id;
        laptop.Change("OneOffItem", deleted, Start.AddMinutes(1), (SyncTable.IsDeleted, true));
        laptop.NewEntry(itemId: deleted);
        laptop.NewEntry(itemId: Guid.NewGuid());
        laptop.NewTimer();

        await laptop.PushAll();
        await desktop.Pull();

        SameRows(laptop, desktop);
    }

    [Fact]
    public async Task Only_the_device_that_started_a_timer_writes_it()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        var timer = laptop.NewTimer();
        await laptop.PushAll();
        await desktop.Pull();

        // As its own change, and as a copy of the whole row.
        var stop = desktop.Change("TimerRun", timer.Id, Start.AddMinutes(1), ("State", TimerRunState.Stopped));
        Assert.Equal(timer.Id, (await IsRefused(HttpStatusCode.Conflict, SyncErrors.OtherDevice, await desktop.TryPush(stop))).Id);
        await IsRefused(HttpStatusCode.Conflict, SyncErrors.OtherDevice, await desktop.TryPush(timer));

        await laptop.Push(laptop.Change("TimerRun", timer.Id, Start.AddMinutes(1), ("State", TimerRunState.Paused), ("PausedAtUtc", Start)));
        var other = await SignIn();
        await other.Pull();
        Assert.Equal((TimerRunState.Paused, laptop.Id), (other.Row<TimerRun>(timer.Id).State, other.Row<TimerRun>(timer.Id).DeviceId));
    }

    [Fact]
    public async Task Of_two_timers_started_offline_the_first_to_reach_the_server_keeps_running()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        var first = laptop.NewTimer().Id;
        var second = desktop.NewTimer().Id;
        desktop.NewItem("Made offline");
        await laptop.PushAll();

        await IsRefused(HttpStatusCode.Conflict, SyncErrors.TimerRunning, await desktop.TryPush([.. desktop.Rows.Values]));
        Assert.Single(await laptop.Pull());

        // The app stops its own timer, which logs the time, and sends everything again.
        desktop.Change("TimerRun", second, Start.AddMinutes(5), ("State", TimerRunState.Stopped));
        desktop.NewEntry();
        await desktop.PushAll();
        await desktop.Pull();
        await laptop.Pull();

        SameRows(laptop, desktop);
        Assert.Equal(TimerRunState.Running, desktop.Row<TimerRun>(first).State);
        Assert.Equal(TimerRunState.Stopped, laptop.Row<TimerRun>(second).State);

        // Once the first one stops, the other device can start one.
        laptop.Change("TimerRun", first, Start.AddMinutes(6), ("State", TimerRunState.Stopped));
        await laptop.PushAll();
        await desktop.Push(desktop.NewTimer());
    }

    [Fact]
    public async Task Two_running_timers_pushed_at_the_same_moment_leave_one()
    {
        var devices = new[] { await SignIn(), await SignIn(), await SignIn(), await SignIn() };

        var replies = await Task.WhenAll(devices.Select(d => d.TryPush(d.NewTimer())));

        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Equal(3, replies.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task A_paused_timer_or_one_that_must_have_ended_does_not_hold_up_another_device()
    {
        var (laptop, desktop) = (await SignIn(), await SignIn());
        await laptop.Push(laptop.NewTimer(TimerRunState.Paused), laptop.NewTimer(endsAt: DateTime.UtcNow.AddMinutes(-1)));

        await desktop.Push(desktop.NewTimer());
    }

    [Fact]
    public async Task A_timer_must_be_in_a_phase_that_its_setup_has()
    {
        var laptop = await SignIn();
        var ended = DateTime.UtcNow.AddMinutes(-10);
        var rounds = TimerSetup.FocusRounds(25, 5, 4);

        foreach (var (setup, phase) in new[] { (rounds, -1), (rounds, 7), (TimerSetup.Countdown(30), 1) })
        {
            var answer = await IsRefused(HttpStatusCode.BadRequest, SyncErrors.InvalidValue, await laptop.TryPush(
                laptop.NewTimer(endsAt: ended, setup: setup, phase: phase)));
            Assert.Equal(("TimerRun", "PhaseIndex"), (answer.Table, answer.Field));
        }

        // The last of four rounds. A later change of the phase alone is checked against the stored setup.
        var last = laptop.NewTimer(endsAt: ended, setup: rounds, phase: 6);
        await laptop.Push(last);
        await IsRefused(HttpStatusCode.BadRequest, SyncErrors.InvalidValue, await laptop.TryPush(
            laptop.Change("TimerRun", last.Id, Start.AddMinutes(1), ("PhaseIndex", 7))));
    }

    [Fact]
    public Task The_synced_fields_are_the_stored_columns() => Use(context =>
    {
        foreach (var table in SyncTable.All.Values)
        {
            var stored = context.Model.FindEntityType(table.RowType)!;
            string[] others = ["Id", ServerDbContext.UserId, ServerDbContext.FieldDevices, SyncColumns.DeviceId, SyncColumns.ServerVersion, SyncColumns.FieldClock];
            var columns = stored.GetProperties().Select(p => p.Name).Concat(stored.GetComplexProperties().Select(p => p.Name)).Except(others);
            Assert.Equal(columns.Order(), table.Fields.Keys.Union([SyncColumns.IsDeleted]).Order());
        }

        Assert.Equal(6, SyncTable.All.Count);
        return Task.CompletedTask;
    });
}
