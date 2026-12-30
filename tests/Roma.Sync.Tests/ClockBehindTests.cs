using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using Roma.App.Sync;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>
/// A computer whose clock is far behind says so, and that is all: it syncs as before, and nothing it stored is changed.
/// The server's clock is the real time. Each computer's clock starts there and stands still until the test moves it.
/// </summary>
public sealed class ClockBehindTests : SyncTest
{
    private const string Message =
        "This computer's clock is behind, so a change made here can be replaced by an older one from another of your computers. "
        + "Correct the date and time in the system settings.";

    private static readonly TimeSpan Behind = TimeSpan.FromHours(2);

    /// <summary>
    /// What a computer stored: every row with each field's value, change time and device.
    /// Without the version number, which a row has only once the server took it.
    /// </summary>
    private static SortedDictionary<Guid, string> Stored(Computer computer) =>
        new(computer.Rows().ToDictionary(r => r.Key, r => Regex.Replace(r.Value, "version [0-9]*, ", "")));

    private async Task<(Computer Mac, Computer Windows)> TwoComputersThatAreToldTheTime()
    {
        var (mac, windows) = await TwoComputers();
        mac.Wire.TellsTime = true;
        windows.Wire.TellsTime = true;
        await AllAgree(mac, windows);
        Assert.Equal((null, null), (mac.Sync.Notice, windows.Sync.Notice));
        return (mac, windows);
    }

    [AvaloniaFact]
    public async Task A_computer_with_its_clock_far_behind_says_so_and_syncs_as_before()
    {
        var (mac, windows) = await TwoComputersThatAreToldTheTime();
        mac.Clock.Advance(-Behind);
        mac.AddItem("Work", "Call the bank");
        mac.AddItem("Work", "Practice guitar", everyDay: true);
        mac.Check("Call the bank");
        var stored = Stored(mac);

        await mac.Syncs();
        Assert.Equal(Message, mac.Sync.Notice);
        Assert.Contains(Message, mac.Screen.Texts);
        Assert.Equal("Synced just now", mac.Sync.StatusText);

        // It only informs. Every row is as the wrong clock stored it: no change time, no day and no item was touched.
        Assert.Equal(stored, Stored(mac));
        Assert.Equal(["[x] Call the bank", "[ ] Practice guitar | every day"], mac.Screen.Items("Work"));

        // And sync goes on: the other computer has the same rows, and is told nothing, because its own clock is right.
        await AllAgree(mac, windows);
        Assert.Equal(stored, Stored(windows));
        Assert.Equal(["[x] Call the bank", "[ ] Practice guitar | every day"], windows.Screen.Items("Work"));
        Assert.Null(windows.Sync.Notice);
        Assert.Equal(Message, mac.Sync.Notice);

        // The person sets the clock right. The app sees that by itself, syncs, and the message goes.
        mac.Pass(Behind);
        mac.Pass(Syncer.Beat);
        await mac.Until(() => !mac.Sync.HasNotice && mac.Sync.Status == SyncStatus.Synced);
        Assert.DoesNotContain(Message, mac.Screen.Texts);
        Assert.Equal(stored, Stored(mac));
        await AllAgree(mac, windows);
    }

    [AvaloniaFact]
    public async Task A_computer_with_a_right_clock_or_one_that_is_ahead_is_told_nothing()
    {
        var (mac, windows) = await TwoComputersThatAreToldTheTime();
        // Ahead by less than the server refuses, and by more.
        windows.Clock.Advance(TimeSpan.FromMinutes(4));
        mac.AddItem("Work", "Call the bank");
        windows.AddItem("Work", "Sort the mail");
        await AllAgree(mac, windows);
        Assert.Equal((null, null), (mac.Sync.Notice, windows.Sync.Notice));

        windows.Clock.Advance(TimeSpan.FromHours(3));
        windows.Check("Call the bank");
        await windows.TriesToSync();
        Assert.StartsWith("This computer's clock is ahead", windows.Sync.Notice);
        await mac.Syncs();
        Assert.Null(mac.Sync.Notice);
    }
}
