using Avalonia.Headless.XUnit;
using Roma.App.Sync;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>
/// One computer deletes a section while the other, offline, still uses it. Each case runs with either computer
/// reaching the server first: no item may go out of sight, and both must end up showing the same list.
/// </summary>
public sealed class DeletedSectionTests : SyncTest
{
    private const string Lost = "No section";

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_deleted_section_goes_from_the_other_computer_and_its_items_are_in_the_chosen_one(bool macFirst)
    {
        var (mac, windows) = await ThreeSections();

        mac.DeleteSection("Errands", "Home");
        await InOrder(macFirst, mac, windows);

        Assert.Equal(["Work 0/1", "Home 0/3"], windows.Screen.Sections);
        Assert.Equal(["[ ] Water the plants", "[ ] Post the letter", "[ ] Buy stamps | every day"], windows.Screen.Items("Home"));
        Assert.Empty(windows.Screen.SectionQuestions);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_item_added_offline_to_a_section_that_was_deleted_meanwhile_stays_in_sight(bool macFirst)
    {
        var (mac, windows) = await ThreeSections();
        Offline(mac, windows);

        mac.DeleteSection("Errands", "Home");
        windows.AddItem("Errands", "Buy milk");
        windows.AddItem("Errands", "Walk", everyDay: true);
        await InOrder(macFirst, mac, windows);

        // The deleted section stays deleted. Its new items wait, first on the list, for a section.
        Assert.Equal([$"{Lost} 0/2", "Work 0/1", "Home 0/3"], mac.Screen.Sections);
        Assert.Equal(["[ ] Buy milk", "[ ] Walk | every day"], mac.Screen.Items(Lost));
        Assert.Equal("0 of 6 done", mac.Screen.Progress);
        // The computer that deleted the section and the one that added the items say the same.
        Assert.Equal(["2 items lost their section, because it was deleted. Choose the section they move to."], mac.Screen.SectionQuestions);
        Assert.Equal(["2 items lost their section, because it was deleted. Choose the section they move to."], windows.Screen.SectionQuestions);

        // They can be used as they are, and moving them on one computer moves them on the other.
        mac.Check("Buy milk");
        windows.Screen.Click("Move the items without a section to Home");
        await InOrder(macFirst, mac, windows);

        Assert.Equal(["Work 0/1", "Home 1/5"], mac.Screen.Sections);
        Assert.Equal(
            ["[ ] Water the plants", "[ ] Post the letter", "[ ] Buy stamps | every day", "[x] Buy milk", "[ ] Walk | every day"],
            mac.Screen.Items("Home"));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Items_moved_offline_into_a_section_that_was_deleted_meanwhile_stay_in_sight(bool macFirst)
    {
        var (mac, windows) = await ThreeSections();
        Offline(mac, windows);

        mac.DeleteSection("Errands", "Home");
        // The other computer deletes another section and moves its item into Errands.
        windows.DeleteSection("Work", "Errands");
        await InOrder(macFirst, mac, windows);

        Assert.Equal([$"{Lost} 0/1", "Home 0/3"], mac.Screen.Sections);
        Assert.Equal(["[ ] Write report"], windows.Screen.Items(Lost));
        Assert.Equal(["[ ] Water the plants", "[ ] Post the letter", "[ ] Buy stamps | every day"], windows.Screen.Items("Home"));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_section_that_was_renamed_offline_stays_deleted(bool macFirst)
    {
        var (mac, windows) = await ThreeSections();
        Offline(mac, windows);

        mac.DeleteSection("Errands", "Home");
        // The later change of the two, which does not bring the section back.
        windows.Rename("Errands", "Shopping");
        Assert.Equal(["Work 0/1", "Home 0/1", "Shopping 0/2"], windows.Screen.Sections);
        await InOrder(macFirst, mac, windows);

        Assert.Equal(["Work 0/1", "Home 0/3"], windows.Screen.Sections);
        Assert.Equal(["[ ] Water the plants", "[ ] Post the letter", "[ ] Buy stamps | every day"], windows.Screen.Items("Home"));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_the_section_that_took_the_items_was_deleted_meanwhile_they_stay_in_sight(bool macFirst)
    {
        var (mac, windows) = await ThreeSections();
        Offline(mac, windows);

        mac.DeleteSection("Errands", "Home");
        windows.DeleteSection("Home", "Work");
        await InOrder(macFirst, mac, windows);

        // Home's own item is in Work. The items of Errands went to Home, which is gone too.
        Assert.Equal([$"{Lost} 0/2", "Work 0/2"], mac.Screen.Sections);
        Assert.Equal(["[ ] Post the letter", "[ ] Buy stamps | every day"], mac.Screen.Items(Lost));
        Assert.Equal(["[ ] Write report", "[ ] Water the plants"], mac.Screen.Items("Work"));

        mac.Screen.Click("Move the items without a section to Work");
        await InOrder(macFirst, mac, windows);
        Assert.Equal(["Work 0/4"], windows.Screen.Sections);
        Assert.Equal(["[ ] Write report", "[ ] Water the plants", "[ ] Post the letter", "[ ] Buy stamps | every day"], windows.Screen.Items("Work"));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_sections_that_each_took_the_others_items_leave_them_in_sight_until_a_new_one_is_named(bool macFirst)
    {
        var (mac, windows) = await TwoComputers();
        mac.AddSection("Home");
        mac.AddItem("Work", "Write report");
        mac.AddItem("Home", "Water the plants");
        mac.AddItem("Home", "Stretch", everyDay: true);
        await AllAgree(mac, windows);
        Offline(mac, windows);

        mac.DeleteSection("Work", "Home");
        windows.DeleteSection("Home", "Work");
        await InOrder(macFirst, mac, windows);

        // Both sections are deleted, and no item is.
        Assert.Equal([$"{Lost} 0/3"], mac.Screen.Sections);
        Assert.Equal(["[ ] Write report", "[ ] Water the plants", "[ ] Stretch | every day"], mac.Screen.Items(Lost).Order(StringComparer.Ordinal).Reverse());
        Assert.Equal(mac.Screen.SectionQuestions, windows.Screen.SectionQuestions);
        Assert.Equal(["3 items lost their section, because it was deleted. There is no section left, so name a new one for them."], windows.Screen.SectionQuestions);

        windows.Screen.Type("Name of the new section for the items without a section", "Inbox");
        windows.Screen.Click("Move the items without a section to the new section");
        await InOrder(macFirst, mac, windows);

        Assert.Equal(["Inbox 0/3"], mac.Screen.Sections);
        Assert.Equal(windows.Screen.Items("Inbox"), mac.Screen.Items("Inbox"));
        Assert.Equal(3, mac.Screen.Items("Inbox").Count);
    }

    [AvaloniaTheory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task The_same_section_deleted_on_both_with_another_section_for_its_items_keeps_every_item(bool macFirst, bool macIsLater)
    {
        var (mac, windows) = await ThreeSections();
        Offline(mac, windows, macIsLater);

        // One of them added an item that the other never saw.
        mac.AddItem("Errands", "Only on the Mac");
        mac.DeleteSection("Errands", "Home");
        windows.DeleteSection("Errands", "Work");
        await InOrder(macFirst, mac, windows);

        // The items both moved are where the later one put them, in their order. The other item is where its computer put it.
        string[] moved = ["[ ] Post the letter", "[ ] Buy stamps | every day"];
        Assert.Equal(
            macIsLater ? ["Work 0/1", "Home 0/4"] : ["Work 0/3", "Home 0/2"],
            windows.Screen.Sections);
        Assert.Equal(
            macIsLater ? ["[ ] Water the plants", .. moved, "[ ] Only on the Mac"] : ["[ ] Water the plants", "[ ] Only on the Mac"],
            windows.Screen.Items("Home"));
        Assert.Equal(macIsLater ? ["[ ] Write report"] : ["[ ] Write report", .. moved], windows.Screen.Items("Work"));
        Assert.Empty(mac.Screen.SectionQuestions);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_timer_that_runs_on_the_other_computer_goes_on_when_its_item_moves(bool macFirst)
    {
        var (mac, windows) = await ThreeSections();
        windows.StartTimer("Post the letter", minutes: 3);
        await AllAgree(windows, mac);
        Assert.Equal("Post the letter | Countdown | 03:00 | On another computer", mac.Screen.TimerBar);

        mac.DeleteSection("Errands", "Home");
        await InOrder(macFirst, mac, windows);

        Assert.Equal("Post the letter | Countdown | 03:00 | On another computer", mac.Screen.TimerBar);
        Assert.Equal("Post the letter | Countdown | 03:00", windows.Screen.TimerBar);
        Assert.Equal(TimerRunState.Running, Assert.Single(windows.Timers()).State);
        Assert.Empty(windows.TimeEntries());

        // It ends as it would have, and checks the item in the section it is in now.
        windows.Pass(TimeSpan.FromMinutes(3));
        mac.Pass(TimeSpan.FromMinutes(3));
        await InOrder(macFirst, mac, windows);
        Assert.Null(windows.Screen.TimerBar);
        Assert.Null(mac.Screen.TimerBar);
        Assert.Equal(["[ ] Water the plants", "[x] Post the letter", "[ ] Buy stamps | every day"], mac.Screen.Items("Home"));
        Assert.Equal(180, Assert.Single(mac.TimeEntries()).Seconds);
    }

    [AvaloniaFact]
    public async Task A_question_that_is_open_follows_what_the_other_computer_did_to_the_section()
    {
        var (mac, windows) = await ThreeSections();
        mac.AddSection("Spare");
        await AllAgree(mac, windows);
        windows.Screen.Click("Delete the section Spare");
        Assert.Equal(["Delete the section \u201cSpare\u201d? It has no items."], windows.Screen.SectionQuestions);

        // The section gets an item elsewhere, so it can no longer be deleted with one answer.
        mac.AddItem("Spare", "Sort the drawer");
        await AllAgree(mac, windows);
        Assert.Equal(["Delete the section \u201cSpare\u201d? Its 1 item moves to the section you choose."], windows.Screen.SectionQuestions);
        Assert.False(windows.Screen.Has<Avalonia.Controls.Button>("Yes, delete the section Spare"));

        // The section is deleted elsewhere, and the question goes with it.
        mac.DeleteSection("Spare", "Work");
        await AllAgree(mac, windows);
        Assert.Empty(windows.Screen.SectionQuestions);
        Assert.Equal(["[ ] Write report", "[ ] Sort the drawer"], windows.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task Items_that_arrive_before_their_section_only_show_until_it_arrives()
    {
        const string waiting = "Section not arrived yet";
        var mac = NewComputer();
        mac.Change(list =>
        {
            var work = list.AddSection("Work").Id;
            list.AddSection("Home");
            for (var i = 0; i < 510; i++)
            {
                list.AddOneOffItem(list.Today, work, $"Item {i}");
            }
        });
        mac.Start();
        await mac.SignIn();
        // The rename is the last change, so the section comes on the second page, after 499 of its items.
        mac.Rename("Work", "Office");
        await mac.Syncs();

        var windows = NewComputer();
        var pulls = 0;
        windows.Wire.Before = (path, _) => path == "/sync/pull" && Interlocked.Increment(ref pulls) > 1
            ? throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused")
            : Task.FromResult<HttpResponseMessage?>(null);
        await windows.SignInOnly();
        Assert.Equal(SyncStatus.Offline, await windows.TriesToSync());

        Assert.Equal([$"{waiting} 0/499", "Home 0/0"], windows.Screen.Sections);
        Assert.Empty(windows.Screen.SectionQuestions);
        Assert.Contains(
            "The section of these items has not arrived on this computer yet. They go to it by themselves once it does, and cannot be changed until then.",
            windows.Screen.Texts);
        Assert.False(windows.Screen.Has<Avalonia.Controls.Button>("Move the items without a section to Home"));
        // Which of the items came on the first page does not matter.
        var item = windows.Screen.Items(waiting)[0]["[ ] ".Length..];
        Assert.False(windows.Screen.Has<Avalonia.Controls.Button>($"Delete {item}"));
        Assert.False(windows.Screen.Button($"Timer for {item}").IsEffectivelyEnabled);
        windows.Check(item);
        Assert.Contains($"[ ] {item}", windows.Screen.Items(waiting));

        windows.Wire.Before = null;
        await windows.Syncs();

        Assert.Equal(["Office 0/510", "Home 0/0"], windows.Screen.Sections);
        Assert.Empty(windows.Wire.Pushes);
        await mac.Syncs();
        Assert.Equal(mac.Rows(), windows.Rows());
        windows.Check(item);
        Assert.Contains($"[x] {item}", windows.Screen.Items("Office"));
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_sync_that_is_cut_inside_a_large_deletion_leaves_every_item_in_a_section(bool cutThePull, bool intoNewSection)
    {
        var target = intoNewSection ? "Inbox" : "Home";
        var mac = NewComputer();
        mac.Change(list =>
        {
            var work = list.AddSection("Work").Id;
            if (!intoNewSection)
            {
                list.AddSection("Home");
            }

            for (var i = 0; i < 510; i++)
            {
                list.AddOneOffItem(list.Today, work, $"Item {i}");
            }
        });
        mac.Start();
        await mac.SignIn();
        var windows = NewComputer();
        await windows.SignIn();

        // More rows than one push or one page holds: 510 moved items, the deleted section, and the new one if there is no other.
        mac.Wire.IsCut = true;
        mac.Pass(TimeSpan.FromMinutes(1));
        if (intoNewSection)
        {
            mac.Screen.Click("Delete the section Work");
            mac.Screen.Type("Name of the new section for the items of Work", "Inbox");
            mac.Screen.Click("Move the items of Work to the new section and delete Work");
        }
        else
        {
            mac.DeleteSection("Work", "Home");
        }

        // A moved item changes again later, and is still sent before the deletion.
        mac.Pass(TimeSpan.FromMinutes(1));
        mac.Check("Item 7");
        mac.Wire.IsCut = false;

        var requests = 0;
        var computer = cutThePull ? windows : mac;
        computer.Wire.Before = (path, _) => path == (cutThePull ? "/sync/pull" : "/sync/push") && Interlocked.Increment(ref requests) > 1
            ? throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused")
            : Task.FromResult<HttpResponseMessage?>(null);
        if (cutThePull)
        {
            // Everything is on the server, and the second page does not arrive.
            await mac.Syncs();
            Assert.Equal(SyncStatus.Offline, await windows.TriesToSync());
        }
        else
        {
            // Only the first push is on the server, and the other computer gets all of it.
            Assert.Equal(SyncStatus.Offline, await mac.TriesToSync());
            await windows.Syncs();
        }

        // The first 500 rows are moves, and with them the new section. Work is still there with the items that have not moved yet.
        var moved = intoNewSection ? 499 : 500;
        Assert.Equal(new[] { $"Work 0/{510 - moved}", $"{target} 0/{moved}" }.Order(), windows.Screen.Sections.Order());
        Assert.Empty(windows.Screen.SectionQuestions);

        computer.Wire.Before = null;
        await AllAgree(mac, windows);

        Assert.Equal([$"{target} 1/510"], windows.Screen.Sections);
        Assert.Empty(windows.Screen.SectionQuestions);
        Assert.Empty(windows.Wire.Pushes);
    }

    /// <summary>Two synced computers with Work (one item), Home (one item) and Errands (an item and one for every day).</summary>
    private async Task<(Computer Mac, Computer Windows)> ThreeSections()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddSection("Home");
        mac.AddSection("Errands");
        mac.AddItem("Work", "Write report");
        mac.AddItem("Home", "Water the plants");
        mac.AddItem("Errands", "Post the letter");
        mac.AddItem("Errands", "Buy stamps", everyDay: true);
        await AllAgree(mac, windows);
        Assert.Equal(["Work 0/1", "Home 0/1", "Errands 0/2"], windows.Screen.Sections);
        return (mac, windows);
    }

    /// <summary>Cuts both connections. Time goes on, further on one computer, so its changes are the later ones.</summary>
    private static void Offline(Computer mac, Computer windows, bool macIsLater = false)
    {
        mac.Wire.IsCut = windows.Wire.IsCut = true;
        mac.Pass(TimeSpan.FromMinutes(macIsLater ? 2 : 1));
        windows.Pass(TimeSpan.FromMinutes(macIsLater ? 1 : 2));
    }

    /// <summary>Connects both again and syncs, one of them first, until they agree.</summary>
    private static async Task InOrder(bool macFirst, Computer mac, Computer windows)
    {
        if (mac.Wire.IsCut)
        {
            Assert.Equal(SyncStatus.Offline, await mac.TriesToSync());
            Assert.Equal(SyncStatus.Offline, await windows.TriesToSync());
            mac.Wire.IsCut = windows.Wire.IsCut = false;
        }

        await (macFirst ? AllAgree(mac, windows) : AllAgree(windows, mac));
    }
}
