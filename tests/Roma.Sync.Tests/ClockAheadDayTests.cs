using Avalonia.Headless.XUnit;
using Roma.App.Sync;
using Roma.Core.Days;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>
/// Items made on a computer whose clock was ahead, once the clock is right again. The Mac has the wrong clock.
/// <para>
/// Which side of 4:00 AM. A day starts at 4:00 AM, and every test computer starts between 12:00 and 1:00 PM in its
/// own zone (<see cref="Computer"/>), whatever the hour the tests run at. So a clock that is 17 hours ahead shows
/// 5:00 to 6:00 AM of the next day, across 4:00 AM, and one that is 2 hours ahead shows 2:00 to 3:00 PM of the same day.
/// </para>
/// </summary>
public sealed class ClockAheadDayTests : SyncTest
{
    private static readonly TimeSpan AcrossFourAm = TimeSpan.FromHours(17);
    private static readonly TimeSpan SameSideOfFourAm = TimeSpan.FromHours(2);

    [AvaloniaFact]
    public async Task Items_added_while_the_clock_was_ahead_across_4_AM_are_on_todays_list_on_both_computers()
    {
        var (mac, windows) = await TwoComputers();
        var (today, date) = (Today(windows), mac.Screen.Date);
        await Passes(mac, AcrossFourAm);
        Assert.Equal(today.AddDays(1), Today(mac));
        mac.AddItem("Work", "Call the bank");
        mac.AddItem("Work", "Stretch", everyDay: true);
        Assert.Equal(today.AddDays(1), Days(mac).Distinct().Single());
        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());
        await windows.Syncs();
        Assert.Empty(windows.Screen.Items("Work"));

        mac.Clock.Advance(-AcrossFourAm);
        await AllAgree(mac, windows);

        Assert.Equal(date, mac.Screen.Date);
        Assert.Equal(["[ ] Call the bank", "[ ] Stretch | every day"], mac.Screen.Items("Work"));
        Assert.Equal(mac.Screen.Items("Work"), windows.Screen.Items("Work"));
        Assert.Equal([today, today], Days(mac));
        Assert.Equal([today, today], Days(windows));
        Assert.False(mac.Sync.HasNotice);
    }

    [AvaloniaFact]
    public async Task An_item_dated_later_on_purpose_stays_on_its_day()
    {
        var (mac, windows) = await TwoComputers();
        var nextWeek = Today(windows).AddDays(7);
        // No screen can date an item later yet. The rows are written the way a later version would write them:
        // one with the right clock, and one while the clock is ahead, for a day later than the day that clock shows.
        mac.AddItem("Work", "Renew passport");
        mac.Sql($"UPDATE OneOffItem SET Day = '{nextWeek:yyyy-MM-dd}'");
        mac.Start();
        await Passes(mac, AcrossFourAm);
        mac.AddItem("Work", "Water the plants", everyDay: true);
        mac.Sql($"UPDATE RoutineItem SET StartsOn = '{nextWeek:yyyy-MM-dd}'");
        mac.Start();
        // The app syncs when it opens. That sync is over before the person goes on, for the reason Passes gives.
        await mac.TriesToSync();
        mac.AddItem("Work", "Call the bank");
        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());

        mac.Clock.Advance(-AcrossFourAm);
        await AllAgree(mac, windows);

        Assert.Equal(["[ ] Call the bank"], windows.Screen.Items("Work"));
        Assert.Equal([Today(windows), nextWeek, nextWeek], Days(windows));
        // Their day comes, and they are on both lists.
        mac.Pass(TimeSpan.FromDays(7));
        windows.Pass(TimeSpan.FromDays(7));
        Assert.Equal(3, windows.Screen.Items("Work").Count);
        Assert.Equal(mac.Screen.Items("Work"), windows.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task A_clock_ahead_on_the_same_side_of_4_AM_changes_no_day()
    {
        var (mac, windows) = await TwoComputers();
        var today = Today(windows);
        await Passes(mac, SameSideOfFourAm);
        Assert.Equal(today, Today(mac));
        mac.AddItem("Work", "Call the bank");
        mac.AddItem("Work", "Stretch", everyDay: true);
        mac.Check("Call the bank");
        mac.Check("Stretch");
        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());
        var (days, checks) = (Days(mac), Checks(mac));

        mac.Clock.Advance(-SameSideOfFourAm);
        await AllAgree(mac, windows);

        Assert.Equal([today, today], days);
        Assert.Equal(days, Days(mac));
        Assert.Equal(checks, Checks(mac));
        Assert.Equal(["[x] Call the bank", "[x] Stretch | every day"], windows.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task Items_from_a_clock_that_was_days_ahead_come_to_today()
    {
        var (mac, windows) = await TwoComputers();
        var today = Today(windows);
        var lead = TimeSpan.FromDays(3);
        await Passes(mac, lead);
        Assert.Equal(today.AddDays(3), Today(mac));
        mac.AddItem("Work", "Call the bank");
        mac.AddItem("Work", "Stretch", everyDay: true);
        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());

        mac.Clock.Advance(-lead);
        await AllAgree(mac, windows);

        Assert.Equal(["[ ] Call the bank", "[ ] Stretch | every day"], windows.Screen.Items("Work"));
        Assert.Equal([today, today], Days(windows));
    }

    [AvaloniaFact]
    public async Task Syncing_again_after_the_correction_changes_nothing_more()
    {
        var (mac, windows) = await TwoComputers();
        await Passes(mac, AcrossFourAm);
        mac.AddItem("Work", "Call the bank");
        mac.AddItem("Work", "Stretch", everyDay: true);
        mac.Check("Stretch");
        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());
        mac.Clock.Advance(-AcrossFourAm);
        await AllAgree(mac, windows);
        var (rows, version, pushes) = (mac.Rows(), mac.Since, mac.Wire.Pushes.Count() + windows.Wire.Pushes.Count());

        mac.Pass(TimeSpan.FromMinutes(10));
        windows.Pass(TimeSpan.FromMinutes(10));
        await AllAgree(mac, windows);
        Assert.Equal(pushes, mac.Wire.Pushes.Count() + windows.Wire.Pushes.Count());
        // After a restart too.
        mac.Start();
        await AllAgree(mac, windows);

        Assert.Empty(mac.Wire.Pushes);
        Assert.Equal(rows, mac.Rows());
        Assert.Equal(version, mac.Since);
    }

    [AvaloniaFact]
    public async Task A_computer_that_received_nothing_in_between_ends_up_the_same()
    {
        var (mac, windows) = await TwoComputers();
        var today = Today(windows);
        // Windows is offline from before the clock goes wrong until after it is right again.
        windows.Wire.IsCut = true;
        await Passes(mac, AcrossFourAm);
        mac.AddItem("Work", "Call the bank");
        mac.AddItem("Work", "Stretch", everyDay: true);
        mac.Check("Stretch");
        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());
        mac.Clock.Advance(-AcrossFourAm);
        await mac.Syncs();
        await mac.Syncs();

        windows.Wire.IsCut = false;
        // And one that is new to the account.
        var linux = NewComputer();
        linux.Clock.Now = windows.Clock.Now;
        await linux.SignIn();
        await AllAgree(mac, windows, linux);

        Assert.Equal(["[ ] Call the bank", "[x] Stretch | every day"], windows.Screen.Items("Work"));
        Assert.Equal(windows.Screen.Items("Work"), linux.Screen.Items("Work"));
        Assert.Equal([today, today], Days(linux));
    }

    [AvaloniaFact]
    public async Task A_moved_item_that_was_checked_is_checked_today_and_not_on_the_day_that_has_not_come()
    {
        var (mac, windows) = await TwoComputers();
        var today = Today(windows);
        await Passes(mac, AcrossFourAm);
        mac.AddItem("Work", "Call the bank");
        mac.AddItem("Work", "Stretch", everyDay: true);
        mac.AddItem("Work", "Walk", everyDay: true);
        mac.Check("Call the bank");
        mac.Check("Stretch");
        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());

        mac.Clock.Advance(-AcrossFourAm);
        await AllAgree(mac, windows);

        Assert.Equal(["[x] Call the bank", "[x] Stretch | every day", "[ ] Walk | every day"], windows.Screen.Items("Work"));
        Assert.Equal("1 of 7 days", windows.Screen.Streak("Stretch"));
        Assert.Equal([$"{today:yyyy-MM-dd} done", $"{today.AddDays(1):yyyy-MM-dd} open"], Checks(windows));

        // The next day comes: the item that was done is gone, and the every-day item is fresh on both.
        mac.Pass(TimeSpan.FromDays(1));
        windows.Pass(TimeSpan.FromDays(1));
        await AllAgree(mac, windows);
        Assert.Equal(["[ ] Stretch | every day", "[ ] Walk | every day"], windows.Screen.Items("Work"));
        // It can be checked on that day like any other. The server keeps the real time and would refuse a change
        // from these clocks, so this one stays on the computer.
        windows.Check("Stretch");
        Assert.Equal(["[x] Stretch | every day", "[ ] Walk | every day"], windows.Screen.Items("Work"));
        Assert.Equal("2 of 7 days", windows.Screen.Streak("Stretch"));
    }

    [AvaloniaFact]
    public async Task A_moved_item_keeps_its_timer_time_and_the_section_it_was_moved_to()
    {
        var (mac, windows) = await TwoComputers();
        var today = Today(windows);
        await Passes(mac, AcrossFourAm);
        mac.AddItem("Work", "Write report");
        // A timer that runs to its end checks its item off, for the day it was started on.
        mac.StartTimer("Write report", minutes: 3);
        await Passes(mac, TimeSpan.FromMinutes(3));
        Assert.Equal(["[x] Write report"], mac.Screen.Items("Work"));
        mac.AddSection("Home");
        mac.DeleteSection("Work", moveItemsTo: "Home");
        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());

        mac.Clock.Advance(-AcrossFourAm);
        await AllAgree(mac, windows);

        Assert.Equal(["Home 1/1"], windows.Screen.Sections);
        Assert.Equal(["[x] Write report"], windows.Screen.Items("Home"));
        var entry = Assert.Single(windows.TimeEntries());
        Assert.Equal((today, 180), (entry.Day, entry.Seconds));
        Assert.Equal(TimerRunState.Finished, Assert.Single(windows.Timers()).State);
        // The time is on today's list and not on tomorrow's.
        await Passes(mac, TimeSpan.FromDays(1));
        mac.Screen.Click("Past days");
        Assert.EndsWith("1 of 1 done · 3m logged", mac.Screen.PastDays[0]);
    }

    /// <summary>The timer starts between 5:00 and 6:00 AM of the next day by the wrong clock, across 4:00 AM.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_paused_timer_of_a_moved_item_goes_on_as_a_timer_of_today(bool finishes)
    {
        var (mac, windows) = await TwoComputers();
        var today = Today(windows);
        await PauseATimerWhileAhead(mac);

        mac.Clock.Advance(-AcrossFourAm);
        await AllAgree(mac, windows);
        var correctedAt = mac.Clock.Now.UtcDateTime;
        mac.Screen.Click("Resume the timer");
        Assert.Equal("Stretch | Countdown | 02:00", mac.Screen.TimerBar);
        // The app that was open all along has not written its old start time back.
        Assert.Equal(correctedAt, Assert.Single(mac.Timers()).StartedAtUtc);
        await Passes(mac, TimeSpan.FromMinutes(finishes ? 2 : 1));
        if (!finishes)
        {
            mac.Screen.Click("Stop the timer");
        }

        Assert.Equal((today, finishes ? 180 : 120), Assert.Single(mac.TimeEntries().Select(e => (e.Day, e.Seconds))));
        Assert.Equal([$"[{(finishes ? 'x' : ' ')}] Stretch | every day"], mac.Screen.Items("Work"));
        Assert.Equal(finishes ? [$"{today:yyyy-MM-dd} done"] : [], Checks(mac));
        Assert.Equal(correctedAt, Assert.Single(mac.Timers()).StartedAtUtc);
    }

    /// <summary>
    /// The timer starts between 5:00 and 6:00 AM of the next day by the wrong clock, across 4:00 AM. The person uses it
    /// while the sync that moves its item is still on its way.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("Resume the timer")]
    [InlineData("Stop the timer")]
    public async Task A_timer_that_is_used_while_its_item_is_being_moved_belongs_to_today(string button)
    {
        var (mac, windows) = await TwoComputers();
        var today = Today(windows);
        await PauseATimerWhileAhead(mac);
        mac.Clock.Advance(-AcrossFourAm);
        var correctedAt = mac.Clock.Now.UtcDateTime;
        var (pushes, isHeld, goOn) = (0, false, new TaskCompletionSource());
        mac.Wire.Before = async (path, _) =>
        {
            // The first push is refused as ahead, and the second one has the moved item.
            if (path == "/sync/push" && ++pushes == 2)
            {
                Volatile.Write(ref isHeld, true);
                await goOn.Task;
            }

            return null;
        };

        var sync = mac.Sync.SyncNow();
        await mac.Until(() => Volatile.Read(ref isHeld));
        mac.Screen.Click(button);
        goOn.SetResult();
        await sync;
        await AllAgree(mac, windows);

        Assert.Equal(correctedAt, Assert.Single(mac.Timers()).StartedAtUtc);
        Assert.All(mac.TimeEntries(), e => Assert.Equal(today, e.Day));
        Assert.Equal(button == "Stop the timer" ? 1 : 0, mac.TimeEntries().Count);
    }

    /// <summary>Adds an every-day item while the clock is ahead, runs its timer of 3 minutes for one minute and pauses it.</summary>
    private static async Task PauseATimerWhileAhead(Computer computer)
    {
        await Passes(computer, AcrossFourAm);
        computer.AddItem("Work", "Stretch", everyDay: true);
        computer.StartTimer("Stretch", minutes: 3);
        await Passes(computer, TimeSpan.FromMinutes(1));
        computer.Screen.Click("Pause the timer");
        // The minute is taken off again, so that setting the clock back by the lead makes it right.
        computer.Clock.Advance(TimeSpan.FromMinutes(-1));
        Assert.Equal(SyncStatus.WrongClock, await computer.TriesToSync());
    }

    /// <summary>
    /// Moves the clock on while the app runs, and lets the sync that the app then starts by itself come to its end,
    /// whatever its answer. The app syncs at once when its clock jumps, and a few seconds after a change. A sync that
    /// is refused shows its notice above the list, which moves every row down, and a click made at that moment lands
    /// where the row was. The app does that on any day, and these tests are not about it, so the person here waits
    /// until the sync is over before clicking.
    /// </summary>
    private static async Task Passes(Computer computer, TimeSpan time)
    {
        computer.Pass(time);
        await computer.TriesToSync();
    }

    private static DateOnly Today(Computer computer) => new DayClock(computer.Clock).Today;

    /// <summary>The stored day of every item, one-off items first.</summary>
    private static List<DateOnly> Days(Computer computer)
    {
        using var context = computer.Database.CreateContext();
        return [.. context.OneOffItems.AsEnumerable().Select(i => i.Day).Order(), .. context.RoutineItems.AsEnumerable().Select(i => i.StartsOn).Order()];
    }

    /// <summary>The stored checks of the every-day items, by day.</summary>
    private static List<string> Checks(Computer computer)
    {
        using var context = computer.Database.CreateContext();
        return [.. context.RoutineChecks.AsEnumerable().OrderBy(c => c.Day).Select(c => $"{c.Day:yyyy-MM-dd} {(c.IsDone ? "done" : "open")}")];
    }
}
