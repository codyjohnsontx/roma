using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Roma.App.Sync;
using Roma.Core.Days;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>
/// What a person sees and keeps on one computer while changes from the other one come in. The two windows share the
/// one keyboard focus of this process, so the other computer always does its part first.
/// </summary>
public sealed class SyncScreenTests : SyncTest
{
    [AvaloniaFact]
    public async Task Text_being_typed_and_its_caret_stay_while_the_list_changes_around_them()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddSection("Home");
        await AllAgree(mac, windows);
        // The section moves below the other one, gets an item and a new name.
        mac.AddItem("Work", "Stretch");
        mac.Screen.Click("Move Work down");
        mac.Screen.Click("Rename Work");
        mac.Screen.Replace("New name for Work", "Office");
        mac.Screen.Click("Save the name");
        await mac.Syncs();
        windows.Screen.Type("New item in Work", "Call the bank");
        windows.Screen.TextBox("New item in Work").CaretIndex = 5;

        await windows.Syncs();

        Assert.Equal(["Home 0/0", "Office 0/1"], windows.Screen.Sections);
        Assert.Equal("New item in Office", windows.Screen.FocusedName);
        windows.Screen.Type("and ");
        Assert.Equal("Call and the bank", windows.Screen.TextBox("New item in Office").Text);
    }

    [AvaloniaFact]
    public async Task An_open_rename_keeps_its_text_and_the_focus()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddSection("Home");
        await AllAgree(mac, windows);
        mac.Screen.Click("Move Work down");
        mac.AddItem("Work", "Stretch");
        await mac.Syncs();
        windows.Screen.Click("Rename Work");
        windows.Screen.Replace("New name for Work", "Offi");

        await windows.Syncs();

        Assert.Equal("New name for Work", windows.Screen.FocusedName);
        windows.Screen.Type("ce");
        windows.Screen.Press(PhysicalKey.Enter);
        Assert.Equal(["Home 0/0", "Office 0/1"], windows.Screen.Sections);
    }

    [AvaloniaFact]
    public async Task The_keyboard_focus_goes_to_the_next_row_when_its_own_row_is_deleted_elsewhere()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        mac.AddItem("Work", "Stretch");
        await AllAgree(mac, windows);
        mac.Screen.Click("Delete Call the bank");
        await mac.Syncs();
        windows.Screen.Button("Rename Work").Focus();
        windows.Screen.Press(PhysicalKey.Tab);
        Assert.Equal("Call the bank", windows.Screen.FocusedName);

        await windows.Syncs();

        Assert.Equal("Stretch", windows.Screen.FocusedName);
        Assert.True(windows.Screen.HasFocusOutline);
    }

    [AvaloniaFact]
    public async Task An_open_picker_stays_open_with_what_was_typed()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddSection("Home");
        mac.AddItem("Work", "Write report");
        await AllAgree(mac, windows);
        mac.AddItem("Work", "Stretch");
        mac.Screen.Click("Move Work down");
        await mac.Syncs();
        windows.Screen.Click("Timer for Write report");
        windows.Screen.Replace("Custom minutes", "4");

        await windows.Syncs();

        Assert.NotNull(windows.Screen.PickerTitle);
        Assert.Equal("Custom minutes", windows.Screen.FocusedName);
        windows.Screen.Type("5");
        Assert.Equal("45", windows.Screen.TextBox("Custom minutes").Text);
        windows.Screen.Click("Start the timer for Write report");
        Assert.Equal("Write report | Countdown | 45:00", windows.Screen.TimerBar);
    }

    [AvaloniaFact]
    public async Task A_picker_whose_item_is_deleted_elsewhere_stays_open_and_says_so()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        await AllAgree(mac, windows);
        mac.Screen.Click("Delete Write report");
        await mac.Syncs();
        windows.Screen.Click("Timer for Write report");

        await windows.Syncs();

        Assert.NotNull(windows.Screen.PickerTitle);
        Assert.Equal("This item was taken off today's list on another computer.", windows.Screen.PickerProblem);
        Assert.False(windows.Screen.Button("Start the timer for Write report").IsEffectivelyEnabled);
        windows.Screen.Press(PhysicalKey.Escape);
        Assert.Null(windows.Screen.PickerTitle);
        Assert.Equal("Past days", windows.Screen.FocusedName);
    }

    [AvaloniaFact]
    public async Task Past_days_shows_the_running_timer_and_changes_that_come_in()
    {
        var (mac, windows) = await TwoComputers();
        windows.AddItem("Work", "Write report");
        windows.StartTimer("Write report");
        windows.Screen.Click("Past days");
        Assert.StartsWith("Write report", windows.Screen.TimerBar);

        mac.AddItem("Work", "Stretch");
        await mac.Syncs();
        await windows.Syncs();

        Assert.StartsWith("Write report", windows.Screen.TimerBar);
        windows.Screen.Click("Stop the timer");
        windows.Screen.Click("Back to today");
        Assert.Equal(2, windows.Screen.Items("Work").Count);
        windows.Screen.Click("Account, signed in as owner@example.com");
        Assert.Contains("Synced just now", windows.Screen.Texts);
    }

    [AvaloniaFact]
    public async Task A_change_is_sent_after_three_seconds_and_the_next_check_comes_later_when_nothing_is_new()
    {
        var (mac, windows) = await TwoComputers();
        // This one finds nothing new, so the Mac is idle.
        await mac.Syncs();
        var pulls = Pulls(mac);
        mac.AddItem("Work", "Call the bank");
        mac.Pass(TimeSpan.FromSeconds(2));
        mac.AddItem("Work", "Stretch");
        Assert.Equal(pulls, Pulls(mac));

        mac.Pass(TimeSpan.FromSeconds(1));
        await mac.Until(() => mac.Sync.Status == SyncStatus.Synced && Pulls(mac) == pulls + 1);
        await windows.Syncs();
        Assert.Equal(2, windows.Screen.Items("Work").Count);

        // It sent a change, then it finds nothing.
        await NextSyncComesAfter(mac, 5);
        await NextSyncComesAfter(mac, 30);

        // It fetches a change of the other computer, then it finds nothing again.
        windows.AddItem("Work", "Write report");
        await windows.Syncs();
        await NextSyncComesAfter(mac, 30);
        Assert.Equal(3, mac.Screen.Items("Work").Count);
        await NextSyncComesAfter(mac, 5);
        await NextSyncComesAfter(mac, 30);
    }

    [AvaloniaFact]
    public async Task A_refused_row_does_not_make_an_idle_computer_check_more_often()
    {
        var mac = await WithRefusedRow();
        mac.AddItem("Work", "Call the bank");
        Assert.Equal(SyncStatus.Problem, await mac.TriesToSync());

        // It sent the good row, then only the refused one is left.
        await NextSyncComesAfter(mac, 5, SyncStatus.Problem);
        await NextSyncComesAfter(mac, 30, SyncStatus.Problem);
        await NextSyncComesAfter(mac, 30, SyncStatus.Problem);
    }

    [AvaloniaFact]
    public async Task A_change_made_during_a_sync_is_sent_after_three_seconds_also_with_a_refused_row()
    {
        var mac = await WithRefusedRow();
        var pulls = Pulls(mac);
        var answer = new TaskCompletionSource();
        mac.Wire.Before = async (path, _) =>
        {
            if (path == "/sync/pull")
            {
                await answer.Task;
            }

            return null;
        };
        var syncing = mac.TriesToSync();
        await mac.Until(() => Pulls(mac) == pulls + 1);
        mac.AddItem("Work", "Call the bank");
        answer.SetResult();
        Assert.Equal(SyncStatus.Problem, await syncing);
        Assert.Equal(0, await Count<OneOffItem>());

        mac.Pass(TimeSpan.FromSeconds(3));
        await mac.Until(() => mac.Sync.Status == SyncStatus.Problem && Pulls(mac) == pulls + 2);
        Assert.Equal(1, await Count<OneOffItem>());
    }

    [AvaloniaFact]
    public async Task It_syncs_at_the_start_and_when_the_computer_wakes()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        await mac.Syncs();
        windows.Start();
        await windows.Until(() => windows.Screen.Items("Work").Count == 1);
        await windows.Until(() => windows.Sync.Status == SyncStatus.Synced);

        // Asleep for less than the usual wait: the look that was due 30 seconds later comes two minutes late.
        var pulls = Pulls(windows);
        windows.Pass(TimeSpan.FromMinutes(2));
        await windows.Until(() => windows.Sync.Status == SyncStatus.Synced && Pulls(windows) == pulls + 1);
    }

    [AvaloniaFact]
    public async Task A_sleeping_server_shows_as_waking_and_the_list_goes_on_working()
    {
        var (mac, _) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        var awake = new TaskCompletionSource();
        mac.Wire.Before = async (_, _) =>
        {
            await awake.Task;
            return null;
        };
        var syncing = mac.TriesToSync();
        await mac.Until(() => mac.Wire.Pushes.Any(p => p.Rows.Any(r => r.Table == "OneOffItem")));
        Assert.Equal("Syncing", mac.Sync.StatusText);

        mac.Pass(Syncer.WakingAfter);
        await mac.Until(() => mac.Sync.Status == SyncStatus.WakingServer);
        Assert.Equal("Waking server", mac.Sync.StatusText);
        mac.Check("Call the bank");
        Assert.Equal(["[x] Call the bank"], mac.Screen.Items("Work"));
        mac.Pass(TimeSpan.FromSeconds(50));
        Assert.Equal("Waking server", mac.Sync.StatusText);

        // Only one sync waits, however often it was due meanwhile.
        Assert.Equal(1, mac.Wire.Pushes.Count(p => p.Rows.Any(r => r.Table == "OneOffItem")));
        awake.SetResult();
        Assert.Equal(SyncStatus.Synced, await syncing);
    }

    [AvaloniaFact]
    public async Task A_second_copy_on_the_same_computer_shows_what_the_first_one_has_pulled()
    {
        var (mac, windows) = await TwoComputers();
        var copy = await SecondCopy(windows);
        await copy.Syncs();
        var shown = new CountingScreen(copy.Sync.Screen!);
        copy.Sync.Screen = shown;
        mac.AddItem("Work", "Call the bank");
        await mac.Syncs();
        await windows.Syncs();
        Assert.Equal(["[ ] Call the bank"], windows.Screen.Items("Work"));

        await copy.Syncs();

        Assert.Equal(["[ ] Call the bank"], copy.Screen.Items("Work"));
        Assert.Equal(1, shown.Count);
        // Nothing is new any more, so the screen is left alone.
        await copy.Syncs();
        Assert.Equal(1, shown.Count);
    }

    [AvaloniaFact]
    public async Task A_second_copy_shows_what_it_has_sent_for_the_first_one()
    {
        var (_, windows) = await TwoComputers();
        var copy = await SecondCopy(windows);
        windows.AddItem("Work", "Call the bank");

        await copy.Syncs();

        Assert.Equal(["[ ] Call the bank"], copy.Screen.Items("Work"));
        await windows.Syncs();
        Assert.Equal(["[ ] Call the bank"], windows.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task A_second_copy_shows_what_the_first_one_has_sent_but_not_pulled()
    {
        var (_, windows) = await TwoComputers();
        var copy = await SecondCopy(windows);
        windows.AddItem("Work", "Call the bank");
        windows.Wire.Before = (path, _) => Task.FromResult(path == "/sync/pull" ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : null);
        Assert.Equal(SyncStatus.ServerTrouble, await windows.TriesToSync());
        Assert.Equal(1, await Count<OneOffItem>());

        await copy.Syncs();

        Assert.Equal(["[ ] Call the bank"], copy.Screen.Items("Work"));
    }

    private sealed class CountingScreen(ISyncScreen screen) : ISyncScreen
    {
        public int Count { get; private set; }

        public bool ShowPulled()
        {
            Count++;
            return screen.ShowPulled();
        }

        public bool StopTimer(Guid id) => screen.StopTimer(id);
    }

    /// <summary>A computer whose only unsent row was refused by the server.</summary>
    private async Task<Computer> WithRefusedRow()
    {
        var (mac, _) = await TwoComputers();
        // The server cannot store this character.
        mac.Change(list => list.AddOneOffItem(list.Today, list.Sections[0].Id, "Bad\0title"));
        mac.Start();
        await mac.Until(() => mac.Sync.Status == SyncStatus.Problem);
        return mac;
    }

    /// <summary>Lets the time pass while the computer is awake, and checks that it syncs by itself after these minutes and not before.</summary>
    private static async Task NextSyncComesAfter(Computer computer, int minutes, SyncStatus status = SyncStatus.Synced)
    {
        var pulls = Pulls(computer);
        for (var time = Syncer.Beat; time < TimeSpan.FromMinutes(minutes); time += Syncer.Beat)
        {
            computer.Pass(Syncer.Beat);
        }

        Assert.Equal(pulls, Pulls(computer));
        Assert.Equal(status == SyncStatus.Synced ? $"Synced {minutes - 1} min ago" : "Sync has a problem", computer.Sync.StatusText);
        computer.Pass(Syncer.Beat);
        await computer.Until(() => computer.Sync.Status == status && Pulls(computer) == pulls + 1);
        Assert.Equal(status == SyncStatus.Synced ? "Synced just now" : "Sync has a problem", computer.Sync.StatusText);
    }

    private static int Pulls(Computer computer) => computer.Wire.Requests.Count(r => r.Path == "/sync/pull");
}
