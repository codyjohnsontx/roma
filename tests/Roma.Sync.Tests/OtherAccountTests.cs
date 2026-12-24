using System.Net;
using Avalonia.Headless.XUnit;
using Roma.App.Sync;
using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Storage;
using Xunit;

namespace Roma.Sync.Tests;

/// <summary>A computer whose list belongs to one person, on which somebody else signs in.</summary>
public sealed class OtherAccountTests : SyncTest
{
    private const string Ben = "ben@example.com";

    private async Task<Computer> BenSignsInOnAnasComputer()
    {
        await Sql($"""INSERT INTO "AllowedUser" ("Email") VALUES ({Ben})""");
        var computer = NewComputer();
        computer.AddSection("Work");
        computer.AddItem("Work", "Call the bank");
        await computer.SignIn();
        await computer.Account.SignOut();
        Google.Person = Roma.Server.Tests.FakeGoogle.Someone(Ben, "2002");
        await computer.Account.SignIn();
        await computer.Until(() => computer.Sync.Status == SyncStatus.OtherAccount);
        return computer;
    }

    [AvaloniaFact]
    public async Task Nothing_is_synced_until_the_person_decides()
    {
        var computer = await BenSignsInOnAnasComputer();
        var requests = Syncs();

        Assert.StartsWith("The list on this computer belongs to owner@example.com, and you are signed in as ben@example.com.", computer.Sync.Notice);
        Assert.Contains(computer.Sync.Notice, computer.Screen.Texts);
        computer.Check("Call the bank");
        computer.Pass(TimeSpan.FromHours(1));
        await computer.TriesToSync();
        Assert.Equal(requests, Syncs());
        // A restart asks again.
        computer.Start();
        await computer.Until(() => computer.Sync.Status == SyncStatus.OtherAccount);

        Assert.Equal(0, Syncs());
        Assert.Equal(1, await Count<Section>());
        Assert.Equal(["[x] Call the bank"], computer.Screen.Items("Work"));

        int Syncs() => computer.Wire.Requests.Count(r => r.Path.StartsWith("/sync", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Signing_out_keeps_the_lists_apart_and_the_owner_goes_on_as_before()
    {
        var computer = await BenSignsInOnAnasComputer();
        computer.Check("Call the bank");

        computer.Screen.Click("Sign out and keep the lists apart");
        await computer.Until(() => computer.Account.IsSignedOut);
        Assert.False(computer.Sync.HasNotice);

        await computer.SignIn();
        var other = NewComputer();
        await other.SignIn();
        Assert.Equal(["[x] Call the bank"], other.Screen.Items("Work"));
    }

    [AvaloniaFact]
    public async Task A_list_handed_over_while_a_push_is_on_its_way_sends_nothing_more_to_the_first_account()
    {
        var computer = NewComputer();
        computer.AddSection("Work");
        await computer.SignIn();
        computer.AddItem("Work", "Call the bank");
        var pushes = computer.Wire.Pushes.Count();
        var arrived = new TaskCompletionSource();
        var goOn = new TaskCompletionSource();
        computer.Wire.Before = async (path, _) =>
        {
            if (path == "/sync/push")
            {
                arrived.TrySetResult();
                await goOn.Task;
            }

            return null;
        };
        var syncing = computer.TriesToSync();
        await arrived.Task;

        // As the person's answer in another open copy of Roma does.
        HandOverToBen(computer);
        computer.Change(list => list.AddOneOffItem(list.Today, list.Sections[0].Id, "Water the plants"));
        goOn.SetResult();

        Assert.Equal(SyncStatus.ServerTrouble, await syncing.WaitAsync(TimeSpan.FromSeconds(20), Cancel));
        Assert.Equal(SyncStatus.OtherAccount, await computer.TriesToSync());
        Assert.Equal(pushes + 1, computer.Wire.Pushes.Count());
        Assert.Equal((1, 1), (await Count<Section>(), await Count<OneOffItem>()));
        Assert.Equal(["OneOffItem", "OneOffItem", "Section"], WaitingForBen(computer));
    }

    [AvaloniaFact]
    public async Task A_list_handed_over_before_an_unknown_version_is_not_taken_back()
    {
        var computer = NewComputer();
        computer.AddSection("Work");
        await computer.SignIn();
        var pushes = computer.Wire.Pushes.Count();
        computer.Wire.Before = (path, _) =>
        {
            if (path != "/sync/pull")
            {
                return Task.FromResult<HttpResponseMessage?>(null);
            }

            HandOverToBen(computer);
            return Task.FromResult<HttpResponseMessage?>(Wire.Refusal(HttpStatusCode.Conflict, SyncErrors.UnknownVersion));
        };

        Assert.Equal(SyncStatus.ServerTrouble, await computer.TriesToSync());

        Assert.Equal(SyncStatus.OtherAccount, await computer.TriesToSync());
        Assert.Equal(pushes, computer.Wire.Pushes.Count());
        Assert.Equal(["Section"], WaitingForBen(computer));
    }

    private static void HandOverToBen(Computer computer) => ChecklistStore.Load(computer.Database).Sync.HandOver("bens-id", Ben);

    private static IEnumerable<string> WaitingForBen(Computer computer) =>
        ChecklistStore.Load(computer.Database).Sync.NextPush("bens-id")!.Rows.Select(r => r.Table.Name).Order();

    [AvaloniaFact]
    public async Task The_list_can_be_added_to_the_other_account_on_purpose()
    {
        var computer = await BenSignsInOnAnasComputer();
        var bens = NewComputer();
        bens.AddSection("Garden");
        await bens.SignIn(Ben, "2002");

        computer.Screen.Click($"Add this list to {Ben}");
        await computer.Until(() => computer.Sync.Status == SyncStatus.Synced);

        Assert.False(computer.Sync.HasNotice);
        await AllAgree(computer, bens);
        Assert.Equal(["Garden 0/0", "Work 0/1"], bens.Screen.Sections.Order());
        // Ana's own list on the server is as it was.
        var anas = NewComputer();
        await anas.SignIn();
        Assert.Equal(["Work 0/1"], anas.Screen.Sections);
    }
}
