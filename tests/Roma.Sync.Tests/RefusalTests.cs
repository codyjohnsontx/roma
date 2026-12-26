using System.Net;
using Avalonia.Headless.XUnit;
using Roma.App.Sync;
using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Roma.Server;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>Every row of the README's table of refusals: what the app does, and that the person's changes are still there.</summary>
public sealed class RefusalTests : SyncTest
{
    private const string Push = "/sync/push";
    private const string Pull = "/sync/pull";

    /// <summary>Answers pushes in the server's place while <paramref name="answer"/> gives something.</summary>
    private static void AnswerPushes(Computer computer, Func<PushRequest, HttpResponseMessage?> answer) =>
        computer.Wire.Before = (path, _) => Task.FromResult(path == Push ? answer(computer.Wire.Pushes.Last()) : null);

    private static int Count(Computer computer, string path) => computer.Wire.Requests.Count(r => r.Path == path);

    [AvaloniaFact]
    public async Task Unauthorized_gets_a_new_token_and_tries_again()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        var refused = 0;
        AnswerPushes(mac, _ => refused++ == 0 ? new HttpResponseMessage(HttpStatusCode.Unauthorized) : null);
        var before = Count(mac, "/connect/token");

        await mac.Syncs();

        Assert.Equal(before + 1, Count(mac, "/connect/token"));
        await AllAgree(mac, windows);
    }

    [AvaloniaFact]
    public async Task Unauthorized_twice_waits_and_does_not_ask_for_tokens_over_and_over()
    {
        var (mac, _) = await TwoComputers();
        mac.Wire.Before = (path, _) => Task.FromResult(path.StartsWith("/sync", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.Unauthorized) : null);
        var before = Count(mac, "/connect/token");

        Assert.Equal(SyncStatus.ServerTrouble, await mac.TriesToSync());

        Assert.Equal(before + 1, Count(mac, "/connect/token"));
        Assert.True(mac.Account.IsSignedIn);
    }

    [AvaloniaFact]
    public async Task A_sign_in_that_has_ended_asks_for_a_new_one_and_keeps_the_changes()
    {
        var (mac, windows) = await TwoComputers();
        await Sql($"""UPDATE "OpenIddictTokens" SET "Status" = 'revoked'""");
        mac.AddItem("Work", "Call the bank");

        Assert.Equal(SyncStatus.Off, await mac.TriesToSync());

        Assert.True(mac.Account.IsSignedOut);
        Assert.StartsWith("Your sign-in has ended.", mac.Account.Message);
        Assert.Equal(["[ ] Call the bank"], mac.Screen.Items("Work"));
        await mac.SignIn();
        await windows.SignInAgain();
        await AllAgree(mac, windows);
    }

    [AvaloniaFact]
    public async Task Not_allowed_stops_and_says_so()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        await Sql($"""DELETE FROM "AllowedUser" """);

        Assert.Equal(SyncStatus.NotAllowed, await mac.TriesToSync());

        Assert.Contains("can no longer sync", mac.Sync.Notice);
        Assert.Equal("Not syncing", mac.Sync.StatusText);
        var requests = mac.Wire.Requests.Count;
        mac.Check("Call the bank");
        mac.Pass(TimeSpan.FromHours(1));
        Assert.Equal(requests, mac.Wire.Requests.Count);
        mac.Clock.Advance(TimeSpan.FromHours(-1));

        // Back on the list, one press goes on.
        await Sql($"""INSERT INTO "AllowedUser" ("Email") VALUES ('owner@example.com')""");
        await mac.Sync.TryAgain();
        Assert.False(mac.Sync.HasNotice);
        await AllAgree(mac, windows);
        Assert.Equal(["[x] Call the bank"], windows.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task Malformed_is_not_repeated_and_fetching_goes_on()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        windows.AddItem("Work", "Stretch");
        await windows.Syncs();
        AnswerPushes(mac, _ => Wire.Refusal(HttpStatusCode.BadRequest, SyncErrors.Malformed));

        Assert.Equal(SyncStatus.Problem, await mac.TriesToSync());
        var pushes = Count(mac, Push);
        Assert.Equal(SyncStatus.Problem, await mac.TriesToSync());

        Assert.Equal(pushes, Count(mac, Push));
        Assert.Contains("could not be synced", mac.Sync.Notice);
        Assert.Equal(["[ ] Call the bank", "[ ] Stretch"], mac.Screen.Items("Work").Order());
        mac.Wire.Before = null;
        await mac.Sync.TryAgain();
        await AllAgree(mac, windows);
    }

    [AvaloniaFact]
    public async Task A_value_the_server_refuses_is_set_aside_and_the_rest_is_synced()
    {
        var (mac, windows) = await TwoComputers();
        // The server cannot store this character.
        mac.Change(list => list.AddOneOffItem(list.Today, list.Sections[0].Id, "Bad\0title"));
        mac.Start();
        await mac.Until(() => mac.Sync.Status == SyncStatus.Problem);
        mac.AddItem("Work", "Call the bank");

        Assert.Equal(SyncStatus.Problem, await mac.TriesToSync());

        Assert.Equal("Sync has a problem", mac.Sync.StatusText);
        Assert.Single(mac.Wire.Pushes, p => p.Rows.Any(r => r.Fields["Title"].Value.GetString() == "Bad\0title"));
        await windows.Syncs();
        Assert.Equal(["[ ] Call the bank"], windows.Screen.Items("Work"));
        Assert.Equal(2, mac.Screen.Items("Work").Count);

        // It is not sent again at the next start either, until it changes. A deleted row is still refused for its title.
        mac.Start();
        await mac.Until(() => mac.Sync.Status == SyncStatus.Problem);
        Assert.Empty(mac.Wire.Pushes);
    }

    [AvaloniaFact]
    public async Task An_unknown_field_waits_for_the_server_to_be_updated()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        windows.AddItem("Work", "Stretch");
        await windows.Syncs();
        AnswerPushes(mac, p => Wire.Refusal(HttpStatusCode.BadRequest, SyncErrors.UnknownField, p.Rows[0], "Title"));

        Assert.Equal(SyncStatus.ServerTooOld, await mac.TriesToSync());

        Assert.Equal("Some changes are not synced", mac.Sync.StatusText);
        Assert.Equal(2, mac.Screen.Items("Work").Count);
        mac.Wire.Before = null;
        // The next try comes by itself.
        mac.Pass(Syncer.Interval);
        await mac.Until(() => mac.Sync.Status == SyncStatus.Synced);
        mac.Clock.Advance(-Syncer.Interval);
        await AllAgree(mac, windows);
    }

    [AvaloniaFact]
    public async Task Something_the_app_does_not_know_stops_the_fetching_where_it_was()
    {
        var (mac, windows) = await TwoComputers();
        windows.AddItem("Work", "Stretch");
        await windows.Syncs();
        var since = mac.Since;
        mac.Wire.Before = (path, _) => Task.FromResult(path == Pull
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"rows":[{"table":"Goal","id":"{{Guid.NewGuid()}}","fields":{} }],"serverVersion":99,"hasMore":false}""") }
            : null);

        Assert.Equal(SyncStatus.AppTooOld, await mac.TriesToSync());

        Assert.Contains("Update Roma", mac.Sync.Notice);
        Assert.Equal(since, mac.Since);
        mac.Wire.Before = null;
        await AllAgree(mac, windows);
    }

    [AvaloniaFact]
    public async Task Too_large_sends_smaller_pushes_with_the_oldest_change_first()
    {
        var (mac, windows) = await TwoComputers();
        for (var i = 0; i < 10; i++)
        {
            mac.Clock.Advance(TimeSpan.FromMilliseconds(1));
            mac.Change(list => list.AddOneOffItem(list.Today, list.Sections[0].Id, $"Item {i}"));
        }

        mac.Start();
        AnswerPushes(mac, p => p.Rows.Count > 3 ? Wire.Refusal(HttpStatusCode.RequestEntityTooLarge, SyncErrors.TooLarge) : null);
        await mac.Until(() => mac.Sync.Status == SyncStatus.Synced);

        var stored = mac.Wire.Pushes.Where(p => p.Rows.Count <= 3).SelectMany(p => p.Rows).Select(r => r.Fields["Title"].Value.GetString());
        Assert.Equal(Enumerable.Range(0, 10).Select(i => $"Item {i}"), stored);
        await AllAgree(mac, windows);
    }

    [AvaloniaFact]
    public async Task A_push_stays_within_the_servers_size_and_a_row_that_is_too_large_is_set_aside()
    {
        var (mac, windows) = await TwoComputers();
        mac.Change(list =>
        {
            var work = list.Sections[0].Id;
            list.AddOneOffItem(list.Today, work, new string('a', PushRequest.MaxBytes));
            list.AddOneOffItem(list.Today, work, new string('b', 600_000));
            list.AddOneOffItem(list.Today, work, new string('c', 600_000));
        });

        Assert.Equal(SyncStatus.Problem, await mac.TriesToSync());

        // The real server refused the first one, and took the others one by one.
        Assert.All(mac.Wire.Pushes, p => Assert.Single(p.Rows));
        await windows.Syncs();
        Assert.Equal(["b", "c"], windows.Screen.Items("Work").Select(i => i[4..5]).Order());
    }

    [AvaloniaFact]
    public async Task Clock_ahead_asks_for_the_right_time_and_then_sends_the_changes()
    {
        var (mac, windows) = await TwoComputers();
        mac.Clock.Advance(TimeSpan.FromHours(2));
        mac.AddItem("Work", "Call the bank");

        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());
        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());
        Assert.Contains("clock is ahead", mac.Sync.Notice);
        Assert.Contains(mac.Sync.Notice, mac.Screen.Texts);
        Assert.Equal(1, await Count<Section>());

        // Setting the clock is enough. Roma notices it at its next look at the clock.
        mac.Clock.Advance(TimeSpan.FromHours(-2) + TimeSpan.FromSeconds(10));
        mac.Sync.CatchUp();
        await mac.Until(() => mac.Sync.Status == SyncStatus.Synced);
        Assert.False(mac.Sync.HasNotice);
        await windows.Syncs();
        // The change counts from now on, so a later one elsewhere wins over it.
        windows.Pass(TimeSpan.FromSeconds(20));
        windows.Check("Call the bank");
        await AllAgree(mac, windows);
        Assert.Equal(["[x] Call the bank"], mac.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task A_corrected_clock_lets_a_later_change_from_elsewhere_win_on_both()
    {
        var (mac, windows) = await TwoComputers();
        mac.Clock.Advance(TimeSpan.FromHours(2));
        // Little enough for the server to accept it.
        windows.Clock.Advance(TimeSpan.FromMinutes(2));
        Rename(mac, "Office");
        Rename(windows, "Job");
        await windows.Syncs();
        // Fetches the other name, which loses to the wrong time.
        Assert.Equal(SyncStatus.WrongClock, await mac.TriesToSync());
        Assert.Equal(["Office 0/0"], mac.Screen.Sections);

        mac.Clock.Advance(TimeSpan.FromHours(-2));
        await AllAgree(mac, windows);

        Assert.Equal(["Job 0/0"], mac.Screen.Sections);

        static void Rename(Computer computer, string name)
        {
            computer.Screen.Click("Rename Work");
            computer.Screen.Replace("New name for Work", name);
            computer.Screen.Click("Save the name");
        }
    }

    [AvaloniaFact]
    public async Task A_clock_that_is_behind_loses_no_change()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        await AllAgree(mac, windows);
        windows.Clock.Advance(TimeSpan.FromHours(-3));

        windows.Check("Call the bank");
        await AllAgree(mac, windows);

        Assert.Equal(["[x] Call the bank"], mac.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task Another_timer_that_keeps_running_is_tried_again_later()
    {
        var (mac, _) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        AnswerPushes(mac, _ => Wire.Refusal(HttpStatusCode.Conflict, SyncErrors.TimerRunning));

        // There is no timer here to stop.
        Assert.Equal(SyncStatus.ServerTrouble, await mac.TriesToSync());

        Assert.False(mac.Sync.HasNotice);
        Assert.Equal(2, Count(mac, Push));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_timer_started_while_the_one_before_is_refused_stops_only_when_it_is_refused_too(bool isRefusedToo)
    {
        var (mac, _) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        mac.AddItem("Work", "Stretch");
        await mac.Syncs();
        mac.StartTimer("Write report");
        var arrived = new TaskCompletionSource();
        var goOn = new TaskCompletionSource();
        mac.Wire.Before = async (path, _) =>
        {
            if (path != Push)
            {
                return null;
            }

            var isFirst = arrived.TrySetResult();
            await goOn.Task;
            var hasRunning = mac.Wire.Pushes.Last().Rows.Any(r => r.Table == nameof(TimerRun) && r.Fields["State"].Value.ToString() == nameof(TimerRunState.Running));
            return isFirst || (isRefusedToo && hasRunning) ? Wire.Refusal(HttpStatusCode.Conflict, SyncErrors.TimerRunning) : null;
        };
        var syncing = mac.TriesToSync();
        await arrived.Task;
        mac.Pass(TimeSpan.FromSeconds(1));
        mac.Screen.Click("Stop the timer");
        mac.StartTimer("Stretch");
        goOn.SetResult();

        Assert.Equal(SyncStatus.Synced, await syncing);

        Assert.Equal(isRefusedToo, mac.Sync.HasNotice);
        Assert.Equal([TimerRunState.Stopped, isRefusedToo ? TimerRunState.Stopped : TimerRunState.Running], mac.Timers().Select(t => t.State));
        Assert.Equal(isRefusedToo, mac.Screen.TimerBar is null);
    }

    [AvaloniaFact]
    public async Task A_refused_timer_of_a_second_copy_that_was_closed_is_stopped_and_logged()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        mac.AddItem("Work", "Stretch");
        await AllAgree(mac, windows);
        var copy = await SecondCopy(windows);
        mac.StartTimer("Write report");
        await mac.Syncs();
        windows.Wire.IsCut = true;
        copy.Wire.IsCut = true;
        copy.StartTimer("Stretch");
        copy.Quit();
        windows.Pass(TimeSpan.FromMinutes(2));
        await windows.TriesToSync();
        Assert.Null(windows.Screen.TimerBar);
        windows.Wire.IsCut = false;

        await windows.Syncs();

        Assert.Contains("already running on another", windows.Sync.Notice);
        // The copy's timer is gone from the bar, which shows the Mac's, two minutes into its 25 by this computer's clock.
        Assert.Equal("Write report | Countdown | 23:00 | On another computer", windows.Screen.TimerBar);
        Assert.Equal(120, Assert.Single(windows.TimeEntries()).Seconds);
        Assert.Equal([TimerRunState.Running, TimerRunState.Stopped], windows.Timers().Select(t => t.State).Order());
    }

    [AvaloniaFact]
    public async Task A_refused_item_of_a_second_copy_is_shown()
    {
        var (_, windows) = await TwoComputers();
        var copy = await SecondCopy(windows);
        copy.AddItem("Work", "Call the bank");
        AnswerPushes(windows, p => Wire.Refusal(HttpStatusCode.BadRequest, SyncErrors.InvalidValue, p.Rows[0], "Title"));

        Assert.Equal(SyncStatus.Problem, await windows.TriesToSync());

        Assert.Equal(["[ ] Call the bank"], windows.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task A_row_of_another_device_is_left_out()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Write report");
        mac.StartTimer("Write report");
        mac.Pass(TimeSpan.FromMinutes(1));
        mac.Screen.Click("Stop the timer");
        AnswerPushes(mac, p => p.Rows.FirstOrDefault(r => r.Table == nameof(TimeEntry)) is { } entry
            ? Wire.Refusal(HttpStatusCode.Conflict, SyncErrors.OtherDevice, entry)
            : null);

        await mac.Syncs();
        await mac.Syncs();

        Assert.Single(mac.Wire.Pushes, p => p.Rows.Any(r => r.Table == nameof(TimeEntry)));
        await windows.Syncs();
        Assert.Equal(["[ ] Write report"], windows.Screen.Items("Work"));
        Assert.Single(mac.TimeEntries());
    }

    [AvaloniaFact]
    public async Task An_unknown_version_starts_from_the_beginning_and_sends_everything()
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        mac.StartTimer("Call the bank");
        mac.Pass(TimeSpan.FromMinutes(1));
        mac.Screen.Click("Stop the timer");
        await AllAgree(mac, windows);
        // The server's data is gone, as after an empty backup was restored.
        await Sql($"""DELETE FROM "Section" """);
        await Sql($"""DELETE FROM "OneOffItem" """);
        await Sql($"""DELETE FROM "TimerRun" """);
        await Sql($"""DELETE FROM "TimeEntry" """);
        await Sql($"""UPDATE "User" SET "LastServerVersion" = 0""");

        // Only the Mac may send its timer and its logged time.
        await windows.Syncs();
        Assert.Equal((1, 1, 0), (await Count<Section>(), await Count<OneOffItem>(), await Count<TimeEntry>()));
        await mac.Syncs();
        await mac.Syncs();
        Assert.Equal((1, 1, 1), (await Count<Section>(), await Count<OneOffItem>(), await Count<TimerRun>()));
        Assert.Equal(["[ ] Call the bank"], windows.Screen.Items("Work"));
    }

    [AvaloniaTheory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound)]
    // A page of the host in front of the server, which stored nothing.
    [InlineData(HttpStatusCode.OK)]
    public async Task Server_trouble_keeps_the_changes_and_tries_again_more_and_more_slowly(HttpStatusCode status)
    {
        var (mac, windows) = await TwoComputers();
        mac.AddItem("Work", "Call the bank");
        var start = mac.Clock.Now;
        List<double> tries = [];
        AnswerPushes(mac, _ =>
        {
            tries.Add((mac.Clock.Now - start).TotalSeconds);
            return new HttpResponseMessage(status) { Content = new StringContent("<h1>Bad gateway</h1>") };
        });
        await mac.TriesToSync();
        for (var i = 0; i < 80; i++)
        {
            mac.Pass(TimeSpan.FromSeconds(15));
            await mac.Until(() => mac.Sync.Status == SyncStatus.ServerTrouble);
        }

        Assert.Equal([0, 15, 45, 105, 225, 465, 765, 1065], tries);
        Assert.Equal("Waiting for the server", mac.Sync.StatusText);
        mac.Wire.Before = null;
        mac.Clock.Advance(start - mac.Clock.Now);
        await AllAgree(mac, windows);
        Assert.Equal(["[ ] Call the bank"], windows.Screen.Items("Work"));
    }
}
