using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Roma.App.Sync;
using Roma.App.Tests;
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
        windows.Screen.Button("Delete the section Work").Focus();
        windows.Screen.Press(PhysicalKey.Tab);
        Assert.Equal("Call the bank", windows.Screen.FocusedName);

        await windows.Syncs();

        Assert.Equal("Stretch", windows.Screen.FocusedName);
        Assert.True(windows.Screen.HasFocusOutline);
    }

    [AvaloniaFact]
    public async Task The_keyboard_focus_goes_to_the_new_answer_when_the_section_gets_an_item_elsewhere()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddSection("Spare");
        await AllAgree(mac, windows);
        mac.AddItem("Spare", "Sort the drawer");
        await mac.Syncs();
        windows.Screen.Click("Delete the section Spare");
        Assert.Equal("Yes, delete the section Spare", windows.Screen.FocusedName);

        await windows.Syncs();

        Assert.Equal("Move the items of Spare to Work and delete Spare", windows.Screen.FocusedName);
    }

    [AvaloniaFact]
    public async Task The_keyboard_focus_goes_to_the_new_answer_when_the_question_no_longer_needs_a_name()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        await AllAgree(mac, windows);
        mac.AddSection("Home");
        await mac.Syncs();
        windows.Screen.Click("Delete the section Work");
        Assert.Equal("Name of the new section for the items of Work", windows.Screen.FocusedName);

        await windows.Syncs();

        Assert.Equal("Move the items of Work to Home and delete Work", windows.Screen.FocusedName);
    }

    [AvaloniaFact]
    public async Task The_keyboard_focus_stays_in_the_question_when_the_section_of_its_answer_is_deleted_elsewhere()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddSection("Home");
        mac.AddSection("Spare");
        mac.AddItem("Work", "Write report");
        await AllAgree(mac, windows);
        mac.DeleteSection("Home");
        await mac.Syncs();
        windows.Screen.Click("Delete the section Work");
        Assert.Equal("Move the items of Work to Home and delete Work", windows.Screen.FocusedName);

        await windows.Syncs();

        Assert.Equal("Move the items of Work to Spare and delete Work", windows.Screen.FocusedName);
    }

    [AvaloniaTheory]
    [InlineData("Write report", "Write report")]
    [InlineData("Delete Write report", "Delete Write report")]
    [InlineData("Rename Work", "Collapse Home, 0 of 1 done")]
    public async Task The_keyboard_focus_follows_an_item_whose_section_is_deleted_elsewhere_or_goes_to_the_next_section(string before, string after)
    {
        var (mac, windows) = await TwoComputers();
        mac.AddSection("Home");
        mac.AddItem("Work", "Write report");
        await AllAgree(mac, windows);
        mac.DeleteSection("Work", "Home");
        await mac.Syncs();
        windows.Screen.Shown<Button>().Single(c => Screen.SpokenName(c) == before).Focus();
        Assert.Equal(before, windows.Screen.FocusedName);

        await windows.Syncs();

        Assert.Equal(["Home 0/1"], windows.Screen.Sections);
        Assert.Equal(after, windows.Screen.FocusedName);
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
    public async Task A_change_is_sent_after_three_seconds_and_everything_is_checked_every_five_minutes()
    {
        var (mac, windows) = await TwoComputers();
        var pulls = Pulls(mac);
        mac.AddItem("Work", "Call the bank");
        mac.Pass(TimeSpan.FromSeconds(2));
        mac.AddItem("Work", "Stretch");
        Assert.Equal(pulls, Pulls(mac));

        mac.Pass(TimeSpan.FromSeconds(1));
        await mac.Until(() => mac.Sync.Status == SyncStatus.Synced && Pulls(mac) == pulls + 1);
        await windows.Syncs();
        Assert.Equal(2, windows.Screen.Items("Work").Count);

        for (var i = 0; i < 9; i++)
        {
            mac.Pass(Syncer.Beat);
        }

        Assert.Equal(pulls + 1, Pulls(mac));
        Assert.Equal("Synced 4 min ago", mac.Sync.StatusText);
        mac.Pass(Syncer.Beat);
        await mac.Until(() => mac.Sync.Status == SyncStatus.Synced && Pulls(mac) == pulls + 2);
        Assert.Equal("Synced just now", mac.Sync.StatusText);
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

        // Asleep for less than the usual five minutes: the look that was due 30 seconds later comes two minutes late.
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

    private static int Pulls(Computer computer) => computer.Wire.Requests.Count(r => r.Path == "/sync/pull");
}
