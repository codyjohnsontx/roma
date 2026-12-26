using Avalonia.Headless.XUnit;
using Roma.App.Sync;
using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>Two computers of one person that change the same list, mostly while both are offline.</summary>
public sealed class TwoComputerTests : SyncTest
{
    [AvaloniaFact]
    public async Task The_first_sign_in_on_each_computer_joins_their_lists()
    {
        var mac = NewComputer();
        var windows = NewComputer();
        mac.AddSection("Work");
        mac.AddItem("Work", "Call the bank");
        windows.AddSection("Home");
        windows.AddItem("Home", "Practice guitar", everyDay: true);
        windows.Check("Practice guitar");

        await mac.SignIn();
        await windows.SignIn();
        await AllAgree(mac, windows);

        Assert.Equal(["[ ] Call the bank"], windows.Screen.Items("Work"));
        Assert.Equal(["[x] Practice guitar | every day"], mac.Screen.Items("Home"));
    }

    [AvaloniaFact]
    public async Task Changes_made_offline_on_both_come_together()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        mac.AddItem("Work", "Write report");
        mac.AddItem("Work", "Stretch", everyDay: true);
        await AllAgree(mac, windows);

        mac.Wire.IsCut = windows.Wire.IsCut = true;
        mac.Pass(TimeSpan.FromMinutes(1));
        windows.Pass(TimeSpan.FromMinutes(2));
        // The same row, but another field on each, and the same field on both.
        mac.Check("Call the bank");
        windows.Screen.Click("Rename Work");
        windows.Screen.Replace("New name for Work", "Office");
        windows.Screen.Click("Save the name");
        mac.Screen.Click("Rename Work");
        mac.Screen.Replace("New name for Work", "Job");
        mac.Screen.Click("Save the name");
        // Both make the row of the same day for the same routine item.
        mac.Check("Stretch");
        windows.Check("Stretch");
        // Deleted here, changed there.
        windows.Screen.Click("Delete Write report");
        mac.Check("Write report");
        mac.AddSection("Home");
        windows.AddItem("Office", "Water the plants");
        Assert.Equal(SyncStatus.Offline, await mac.TriesToSync());
        Assert.Equal(SyncStatus.Offline, await windows.TriesToSync());

        mac.Wire.IsCut = windows.Wire.IsCut = false;
        await AllAgree(mac, windows);

        // The later name wins, the deleted item stays deleted, and nothing else is lost.
        Assert.Equal(["Office 2/3", "Home 0/0"], mac.Screen.Sections);
        Assert.Equal(["[x] Call the bank", "[x] Stretch | every day", "[ ] Water the plants"], mac.Screen.Items("Office"));
    }

    [AvaloniaFact]
    public async Task Changes_made_while_signed_out_are_sent_at_the_next_sign_in()
    {
        var (mac, windows) = await TwoComputers();
        await mac.Account.SignOut();
        Assert.Equal(SyncStatus.Off, mac.Sync.Status);
        var requests = mac.Wire.Requests.Count;

        mac.AddItem("Work", "Call the bank");
        mac.Pass(TimeSpan.FromHours(1));
        Assert.Equal(requests, mac.Wire.Requests.Count);
        mac.Clock.Advance(TimeSpan.FromHours(-1));

        await mac.SignIn();
        await AllAgree(mac, windows);
        Assert.Equal(["[ ] Call the bank"], windows.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task Another_computers_timer_is_stored_and_left_alone()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        mac.StartTimer("Write report");
        await mac.Syncs();
        await windows.Syncs();

        Assert.Equal(mac.Timers(), windows.Timers());
        Assert.EndsWith("On another computer", windows.Screen.TimerBar);

        // Its end passes on Windows, also over a restart. Only the Mac may finish it.
        windows.Pass(TimeSpan.FromMinutes(30));
        windows.Start();
        await windows.Until(() => windows.Sync.Status == SyncStatus.Synced);
        Assert.Null(windows.Screen.TimerBar);
        Assert.Equal(["[ ] Write report"], windows.Screen.Items("Work"));
        Assert.Empty(windows.TimeEntries());
        Assert.Equal(TimerRunState.Running, Assert.Single(windows.Timers()).State);
        Assert.DoesNotContain(windows.Wire.Pushes, p => p.Rows.Any(r => r.Table == nameof(TimerRun)));
        windows.Clock.Advance(TimeSpan.FromMinutes(-30));

        mac.Pass(TimeSpan.FromMinutes(4));
        mac.Screen.Click("Stop the timer");
        await AllAgree(mac, windows);
        Assert.Equal(4 * 60, Assert.Single(windows.TimeEntries()).Seconds);
        Assert.Equal(TimerRunState.Stopped, Assert.Single(windows.Timers()).State);
    }

    [AvaloniaFact]
    public async Task Of_two_timers_started_offline_the_first_to_arrive_keeps_running()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        mac.AddItem("Work", "Stretch");
        await AllAgree(mac, windows);
        mac.StartTimer("Write report");
        windows.Wire.IsCut = true;
        windows.StartTimer("Stretch");
        windows.Pass(TimeSpan.FromMinutes(2));
        await mac.Syncs();

        await windows.TriesToSync();
        windows.Wire.IsCut = false;
        await windows.Syncs();

        // Its own timer is stopped as usual, with its time logged, and the person is told why.
        // The bar shows the timer that goes on, two minutes into its 25 by this computer's clock.
        Assert.Equal("Write report | Countdown | 23:00 | On another computer", windows.Screen.TimerBar);
        Assert.Contains("already running on another", windows.Sync.Notice);
        Assert.Contains(windows.Sync.Notice, windows.Screen.Texts);
        windows.Screen.Click("Close the sync message");
        Assert.False(windows.Sync.HasNotice);

        await AllAgree(mac, windows);
        Assert.NotNull(mac.Screen.TimerBar);
        Assert.Equal(120, Assert.Single(mac.TimeEntries()).Seconds);
        Assert.Equal([TimerRunState.Running, TimerRunState.Stopped], mac.Timers().Select(t => t.State).Order());
    }

    [AvaloniaFact]
    public async Task A_timer_that_is_replaced_offline_arrives_stopped_before_the_new_one()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        mac.AddItem("Work", "Stretch");
        mac.StartTimer("Write report");
        await mac.Syncs();
        mac.Pass(TimeSpan.FromSeconds(90));
        mac.StartTimer("Stretch");

        await AllAgree(mac, windows);

        Assert.False(mac.Sync.HasNotice);
        Assert.StartsWith("Stretch", mac.Screen.TimerBar);
        Assert.Equal([TimerRunState.Stopped, TimerRunState.Running], windows.Timers().Select(t => t.State));
    }

    [AvaloniaFact]
    public async Task A_push_whose_answer_was_lost_is_sent_again_and_counts_once()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        mac.StartTimer("Write report");
        mac.Pass(TimeSpan.FromMinutes(2));
        await mac.Syncs();
        mac.Screen.Click("Stop the timer");
        mac.Wire.LoseReply = "/sync/push";

        Assert.Equal(SyncStatus.Offline, await mac.TriesToSync());
        // The other computer already has it, and changes it before the first one tries again.
        await windows.Syncs();
        windows.Pass(TimeSpan.FromMinutes(3));
        windows.Check("Write report");
        await windows.Syncs();
        await AllAgree(mac, windows);

        Assert.Equal(["[x] Write report"], mac.Screen.Items("Work"));
        Assert.Equal(120, Assert.Single(windows.TimeEntries()).Seconds);
        Assert.Equal(1, await Count<TimeEntry>());
    }

    [AvaloniaFact]
    public async Task A_change_made_while_a_push_is_on_its_way_is_sent_next()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        var arrived = new TaskCompletionSource();
        var goOn = new TaskCompletionSource();
        mac.Wire.Before = async (path, _) =>
        {
            if (path == "/sync/push")
            {
                arrived.TrySetResult();
                await goOn.Task;
            }

            return null;
        };
        var syncing = mac.TriesToSync();
        await arrived.Task;

        // The same row that is on its way, and a new one.
        mac.Pass(TimeSpan.FromSeconds(1));
        mac.Check("Write report");
        mac.AddItem("Work", "Stretch");
        goOn.SetResult();
        await syncing;

        await AllAgree(mac, windows);
        Assert.Equal(["[x] Write report", "[ ] Stretch"], windows.Screen.Items("Work"));
    }

    [AvaloniaTheory]
    [InlineData("/sync/push")]
    [InlineData("/sync/pull")]
    public async Task Closing_the_app_in_the_middle_of_a_sync_loses_nothing(string path)
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        windows.AddItem("Work", "Stretch");
        await windows.Syncs();
        var arrived = new TaskCompletionSource();
        mac.Wire.Before = async (p, _) =>
        {
            if (p == path)
            {
                arrived.TrySetResult();
                await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
            }

            return null;
        };
        _ = mac.Sync.SyncNow();
        await arrived.Task;
        mac.Check("Write report");

        mac.Start();
        await mac.Until(() => mac.Sync.Status == SyncStatus.Synced);

        await AllAgree(mac, windows);
        Assert.Equal(["[x] Write report", "[ ] Stretch"], windows.Screen.Items("Work").Order(StringComparer.Ordinal).Reverse());
    }

    [AvaloniaFact]
    public async Task A_long_list_comes_over_in_pages()
    {
        var mac = NewComputer();
        mac.Change(list =>
        {
            var work = list.AddSection("Work").Id;
            for (var i = 0; i < 1100; i++)
            {
                list.AddOneOffItem(list.Today, work, $"Item {i}");
            }
        });
        mac.Start();
        await mac.SignIn();
        Assert.Equal([500, 500, 101], mac.Wire.Pushes.Select(p => p.Rows.Count));

        var windows = NewComputer();
        await windows.SignIn();
        Assert.Equal(3, windows.Wire.Requests.Count(r => r.Path == "/sync/pull"));
        await windows.Syncs();
        await mac.Syncs();
        Assert.Equal(mac.Rows(), windows.Rows());
        // What came from the server is not sent back.
        Assert.Empty(windows.Wire.Pushes);
    }
}
