using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Roma.App.Sync;
using Roma.App.Timers;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>
/// A timer that runs on one of a person's computers, as the other one shows it: in the timer bar, without buttons,
/// from the rows that sync stored and its own clock. The Mac runs the timer and Windows shows it.
/// </summary>
public sealed class OtherComputerTimerTests : SyncTest
{
    private const string Elsewhere = "On another computer";

    [AvaloniaFact]
    public async Task It_shows_in_the_bar_without_buttons_and_counts_down_by_this_computers_clock()
    {
        var (mac, windows) = await TwoComputersWith("Write report");
        mac.StartTimer("Write report");
        await Syncs(mac, windows);

        Assert.Equal($"Write report | Countdown | 25:00 | {Elsewhere}", windows.Screen.TimerBar);
        Assert.Empty(windows.Screen.Shown<Button>(windows.Screen.Shown<TimerBarView>().Single()));
        Assert.Equal("Write report | Countdown | 25:00", mac.Screen.TimerBar);

        // Nothing arrives from here on. The time left comes from the stored end time and this computer's clock.
        windows.Wire.IsCut = true;
        windows.Pass(TimeSpan.FromSeconds(83));
        Assert.Equal($"Write report | Countdown | 23:37 | {Elsewhere}", windows.Screen.TimerBar);
        windows.Pass(TimeSpan.FromSeconds(1));
        Assert.Equal($"Write report | Countdown | 23:36 | {Elsewhere}", windows.Screen.TimerBar);
    }

    [AvaloniaFact]
    public async Task It_goes_away_when_its_last_phase_must_have_ended_and_this_computer_writes_nothing()
    {
        var (mac, windows) = await TwoComputersWith("Write report");
        mac.StartTimer("Write report", minutes: 3);
        await Syncs(mac, windows);
        var stored = windows.Rows();
        windows.Wire.IsCut = true;

        windows.Pass(TimeSpan.FromSeconds(179));
        Assert.Equal($"Write report | Countdown | 00:01 | {Elsewhere}", windows.Screen.TimerBar);
        windows.Pass(TimeSpan.FromSeconds(1));
        Assert.Null(windows.Screen.TimerBar);

        // Only the Mac may finish it. Here nothing is checked, logged or changed, and nothing waits to be sent.
        Assert.Equal(["[ ] Write report"], windows.Screen.Items("Work"));
        Assert.Equal(stored, windows.Rows());
        windows.Wire.IsCut = false;
        await windows.Syncs();
        Assert.DoesNotContain(windows.Wire.Pushes, p => p.Rows.Any(r => r.Table is nameof(TimerRun) or nameof(TimeEntry)));
        Assert.Equal(TimerRunState.Running, Assert.Single(windows.Timers()).State);

        // The Mac finishes it, and its check and its time come over as any other change does.
        mac.Pass(TimeSpan.FromMinutes(3));
        await Syncs(mac, windows);
        Assert.Null(windows.Screen.TimerBar);
        Assert.Equal(["[x] Write report"], windows.Screen.Items("Work"));
        Assert.Equal(180, Assert.Single(windows.TimeEntries()).Seconds);
    }

    [AvaloniaFact]
    public async Task A_paused_one_shows_as_paused_and_stands_still_until_it_goes_on()
    {
        var (mac, windows) = await TwoComputersWith("Write report");
        mac.StartTimer("Write report");
        Pass(TimeSpan.FromMinutes(2), mac, windows);
        mac.Screen.Click("Pause the timer");
        await Syncs(mac, windows);
        Assert.Equal($"Write report | Countdown, paused | 23:00 | {Elsewhere}", windows.Screen.TimerBar);

        Pass(TimeSpan.FromMinutes(2), mac, windows);
        Assert.Equal($"Write report | Countdown, paused | 23:00 | {Elsewhere}", windows.Screen.TimerBar);

        mac.Screen.Click("Resume the timer");
        await Syncs(mac, windows);
        Assert.Equal($"Write report | Countdown | 23:00 | {Elsewhere}", windows.Screen.TimerBar);
        windows.Pass(TimeSpan.FromSeconds(30));
        Assert.Equal($"Write report | Countdown | 22:30 | {Elsewhere}", windows.Screen.TimerBar);
    }

    [AvaloniaFact]
    public async Task Rounds_move_on_through_their_phases_without_a_sync()
    {
        var (mac, windows) = await TwoComputersWith("Write report");
        mac.StartRounds("Write report", focusMinutes: 25, breakMinutes: 5, rounds: 2);
        await Syncs(mac, windows);
        windows.Wire.IsCut = true;
        Assert.Equal($"Write report | Round 1 of 2, focus | 25:00 | {Elsewhere}", windows.Screen.TimerBar);

        windows.Pass(TimeSpan.FromMinutes(26));
        Assert.Equal($"Write report | Round 1 of 2, break | 04:00 | {Elsewhere}", windows.Screen.TimerBar);
        windows.Pass(TimeSpan.FromMinutes(4));
        Assert.Equal($"Write report | Round 2 of 2, focus | 25:00 | {Elsewhere}", windows.Screen.TimerBar);
        windows.Pass(TimeSpan.FromMinutes(25));
        Assert.Null(windows.Screen.TimerBar);

        // The row is still as the Mac sent it, in its first phase.
        Assert.Equal((TimerRunState.Running, 0), (windows.Timers()[0].State, windows.Timers()[0].PhaseIndex));
        Assert.Empty(windows.TimeEntries());
    }

    [AvaloniaFact]
    public async Task This_computers_own_timer_takes_the_bar()
    {
        var (mac, windows) = await TwoComputersWith("Write report", "Stretch");
        mac.StartTimer("Write report");
        mac.Screen.Click("Pause the timer");
        await Syncs(mac, windows);
        Assert.Equal($"Write report | Countdown, paused | 25:00 | {Elsewhere}", windows.Screen.TimerBar);

        // A paused timer does not keep another computer from running one, so the picker has nothing to say about it.
        windows.Screen.Click("Timer for Stretch");
        Assert.Null(windows.Screen.PickerStops);
        windows.Screen.Click("Start the timer for Stretch");
        Assert.Equal("Stretch | Countdown | 25:00", windows.Screen.TimerBar);
        Assert.True(windows.Screen.Has<Button>("Pause the timer"));
        await Syncs(windows, mac);
        Assert.False(windows.Sync.HasNotice);
        Assert.Equal("Stretch | Countdown | 25:00", windows.Screen.TimerBar);
        // The Mac has its own timer too, so its bar stays with that one.
        Assert.Equal("Write report | Countdown, paused | 25:00", mac.Screen.TimerBar);

        windows.Screen.Click("Stop the timer");
        Assert.Equal($"Write report | Countdown, paused | 25:00 | {Elsewhere}", windows.Screen.TimerBar);
    }

    [AvaloniaFact]
    public async Task A_timer_started_here_while_one_runs_elsewhere_is_warned_about_and_stopped_by_the_next_sync()
    {
        var (mac, windows) = await TwoComputersWith("Write report", "Stretch");
        mac.StartTimer("Write report");
        await Syncs(mac, windows);

        windows.Screen.Click("Timer for Stretch");
        Assert.Equal(
            "A timer is running on another of your computers. If it is still going when Roma next syncs, a timer you start here is stopped and its focus time is logged.",
            windows.Screen.PickerStops);
        windows.Screen.Click("Start the timer for Stretch");
        Assert.Equal("Stretch | Countdown | 25:00", windows.Screen.TimerBar);
        windows.Pass(TimeSpan.FromSeconds(2));

        // The server lets the first one go on, and this one is stopped as the server's README says.
        await windows.Syncs();
        Assert.Equal($"Write report | Countdown | 24:58 | {Elsewhere}", windows.Screen.TimerBar);
        Assert.Contains("already running on another", windows.Sync.Notice);
        Assert.Contains(windows.Sync.Notice, windows.Screen.Texts);
        Assert.Equal(2, Assert.Single(windows.TimeEntries()).Seconds);
        Assert.Equal(["[ ] Write report", "[ ] Stretch"], windows.Screen.Items("Work"));

        await mac.Syncs();
        Assert.Equal("Write report | Countdown | 25:00", mac.Screen.TimerBar);
        Assert.Equal(TimerRunState.Running, mac.Timers().Single(t => t.DeviceId == mac.Database.DeviceId).State);
    }

    [AvaloniaFact]
    public async Task The_open_picker_stops_warning_once_the_other_timer_must_have_ended()
    {
        var (mac, windows) = await TwoComputersWith("Write report", "Stretch");
        mac.StartTimer("Write report", minutes: 10);
        await Syncs(mac, windows);
        windows.Screen.Click("Timer for Stretch");
        Assert.NotNull(windows.Screen.PickerStops);
        windows.Wire.IsCut = true;

        windows.Pass(TimeSpan.FromMinutes(10));

        Assert.NotNull(windows.Screen.PickerTitle);
        Assert.Null(windows.Screen.PickerStops);
        Assert.Null(windows.Screen.TimerBar);
    }

    [AvaloniaFact]
    public async Task Stopping_it_there_takes_it_off_the_bar_here_at_the_next_sync()
    {
        var (mac, windows) = await TwoComputersWith("Write report");
        mac.StartTimer("Write report");
        await Syncs(mac, windows);
        windows.Wire.IsCut = true;
        Pass(TimeSpan.FromMinutes(4), mac, windows);
        mac.Screen.Click("Stop the timer");
        await mac.Syncs();
        // Until this computer hears of it, it goes on counting.
        Assert.Equal($"Write report | Countdown | 21:00 | {Elsewhere}", windows.Screen.TimerBar);

        windows.Wire.IsCut = false;
        await windows.Syncs();

        Assert.Null(windows.Screen.TimerBar);
        Assert.Equal(["[ ] Write report"], windows.Screen.Items("Work"));
        Assert.Equal(240, Assert.Single(windows.TimeEntries()).Seconds);
    }

    [AvaloniaFact]
    public async Task A_timer_for_an_item_that_is_deleted_or_missing_here_still_shows()
    {
        var (mac, windows) = await TwoComputersWith("Write report", "Stretch");
        mac.StartTimer("Write report");
        await Syncs(mac, windows);

        windows.Screen.Click("Delete Write report");
        Assert.Equal($"An item that is not on this list | Countdown | 25:00 | {Elsewhere}", windows.Screen.TimerBar);
        Assert.Equal(["[ ] Stretch"], windows.Screen.Items("Work"));

        // The same after a restart, with no row at all for the item, as when the timer arrives before its item.
        windows.Sql("DELETE FROM OneOffItem");
        windows.Pass(TimeSpan.FromMinutes(2));
        windows.Start();
        await windows.Until(() => windows.Sync.Status == SyncStatus.Synced);
        Assert.Equal($"An item that is not on this list | Countdown | 23:00 | {Elsewhere}", windows.Screen.TimerBar);
        Assert.Empty(windows.Screen.Items("Work"));
        windows.AddItem("Work", "Call the bank");
        Assert.Equal(["[ ] Call the bank"], windows.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task A_clock_that_is_behind_the_other_one_shows_the_whole_phase_until_it_has_caught_up()
    {
        var (mac, windows) = await TwoComputersWith("Write report");
        // The Mac's clock is four minutes ahead, so to this computer the phase has not begun.
        mac.Pass(TimeSpan.FromMinutes(4));
        mac.StartTimer("Write report");
        await Syncs(mac, windows);
        Assert.Equal($"Write report | Countdown | 25:00 | {Elsewhere}", windows.Screen.TimerBar);

        windows.Pass(TimeSpan.FromMinutes(3));
        Assert.Equal($"Write report | Countdown | 25:00 | {Elsewhere}", windows.Screen.TimerBar);
        windows.Pass(TimeSpan.FromMinutes(2));
        Assert.Equal($"Write report | Countdown | 24:00 | {Elsewhere}", windows.Screen.TimerBar);
    }

    [AvaloniaFact]
    public async Task A_clock_that_is_ahead_of_the_other_one_shows_less_time_and_then_nothing()
    {
        var (mac, windows) = await TwoComputersWith("Write report");
        windows.Pass(TimeSpan.FromMinutes(10));
        mac.StartTimer("Write report");
        await Syncs(mac, windows);
        Assert.Equal($"Write report | Countdown | 15:00 | {Elsewhere}", windows.Screen.TimerBar);

        // To this computer it has ended. To the Mac it has 25 minutes left, and it stays the Mac's to finish.
        windows.Pass(TimeSpan.FromMinutes(15));
        await Syncs(mac, windows);

        Assert.Null(windows.Screen.TimerBar);
        Assert.Equal("Write report | Countdown | 25:00", mac.Screen.TimerBar);
        Assert.Equal(["[ ] Write report"], windows.Screen.Items("Work"));
        Assert.Empty(windows.TimeEntries());
    }

    [AvaloniaFact]
    public async Task It_shows_on_Past_days_too()
    {
        var (mac, windows) = await TwoComputersWith("Write report");
        windows.Screen.Click("Past days");
        mac.StartTimer("Write report");
        await Syncs(mac, windows);
        Assert.Equal($"Write report | Countdown | 25:00 | {Elsewhere}", windows.Screen.TimerBar);

        windows.Wire.IsCut = true;
        Pass(TimeSpan.FromMinutes(1), mac, windows);
        Assert.Equal($"Write report | Countdown | 24:00 | {Elsewhere}", windows.Screen.TimerBar);

        mac.Screen.Click("Stop the timer");
        await mac.Syncs();
        windows.Wire.IsCut = false;
        await windows.Syncs();
        Assert.Null(windows.Screen.TimerBar);
        windows.Screen.Click("Back to today");
        Assert.Equal(["[ ] Write report"], windows.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task It_shows_only_while_somebody_is_signed_in()
    {
        var (mac, windows) = await TwoComputersWith("Write report");
        mac.StartTimer("Write report");
        mac.Screen.Click("Pause the timer");
        await Syncs(mac, windows);
        Assert.NotNull(windows.Screen.TimerBar);

        // Signed out, nothing more is heard of it, so it would stay paused on screen for good.
        await windows.Account.SignOut();
        Assert.Null(windows.Screen.TimerBar);

        await windows.SignIn();
        Assert.Equal($"Write report | Countdown, paused | 25:00 | {Elsewhere}", windows.Screen.TimerBar);
    }

    /// <summary>Two synced computers with these items in "Work".</summary>
    private async Task<(Computer Mac, Computer Windows)> TwoComputersWith(params string[] items)
    {
        var (mac, windows) = await TwoComputers();
        foreach (var item in items)
        {
            mac.AddItem("Work", item);
        }

        await AllAgree(mac, windows);
        return (mac, windows);
    }

    /// <summary>Time passes for each of the computers.</summary>
    private static void Pass(TimeSpan time, params Computer[] computers)
    {
        foreach (var computer in computers)
        {
            computer.Pass(time);
        }
    }

    /// <summary>What the first computer has reaches the second one.</summary>
    private static async Task Syncs(Computer from, Computer to)
    {
        await from.Syncs();
        await to.Syncs();
    }
}
