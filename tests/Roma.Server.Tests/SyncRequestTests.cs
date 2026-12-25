using System.Net;
using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
using Roma.Core.Sync;
using Xunit;

namespace Roma.Server.Tests;

/// <summary>Who gets an answer, and which requests are refused.</summary>
public class SyncRequestTests : SyncTest
{
    [Fact]
    public async Task A_refused_push_stores_none_of_its_rows()
    {
        var laptop = await SignIn();
        var good = laptop.NewItem("Good");

        var answer = await IsRefused(HttpStatusCode.Conflict, SyncErrors.ClockAhead, await laptop.TryPush(
            good, laptop.NewItem("From the future", DateTime.UtcNow.AddMinutes(10))));
        Assert.Equal("OneOffItem", answer.Table);
        // Found only once the first row is written.
        answer = await IsRefused(HttpStatusCode.BadRequest, SyncErrors.InvalidValue, await laptop.TryPush(
            good, laptop.Change("Section", Guid.NewGuid(), Start, ("Name", "No sort order"))));
        Assert.Equal(("Section", "SortOrder"), (answer.Table, answer.Field));
        await IsRefused(HttpStatusCode.BadRequest, SyncErrors.InvalidValue, await laptop.TryPush(
            good, laptop.Change("RoutineCheck", Guid.NewGuid(), Start, ("RoutineItemId", Guid.NewGuid()), ("Day", Today))));

        Assert.Empty(await laptop.Pull());
        await laptop.Push(good, laptop.NewItem("Slightly ahead", DateTime.UtcNow.AddMinutes(4)));
        Assert.Equal(2, (await laptop.Pull()).Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("""{"rows":[]}""")]
    [InlineData("""{"deviceId":"6f1c7c1e-0000-0000-0000-000000000000"}""")]
    [InlineData("""{"deviceId":"6f1c7c1e-0000-0000-0000-000000000000","rows":[null]}""")]
    [InlineData("""{"deviceId":"6f1c7c1e-0000-0000-0000-000000000000","rows":[],"userId":"6f1c7c1e-0000-0000-0000-000000000000"}""")]
    [InlineData("""{"deviceId":"6f1c7c1e-0000-0000-0000-000000000000","rows":[{"table":"Section","id":"6f1c7c1e-0000-0000-0000-000000000000","fields":{"Name":null}}]}""")]
    [InlineData("""{"deviceId":"6f1c7c1e-0000-0000-0000-000000000000","rows":[{"table":"Section","id":"6f1c7c1e-0000-0000-0000-000000000000","fields":{"Name":{"value":"x"}}}]}""")]
    [InlineData("""{"deviceId":"6f1c7c1e-0000-0000-0000-000000000000","rows":[{"table":"Section","id":"6f1c7c1e-0000-0000-0000-000000000000","fields":{},"fields":{}}]}""")]
    public async Task A_body_that_is_not_a_push_is_refused(string body) =>
        await IsRefused(HttpStatusCode.BadRequest, SyncErrors.Malformed, await (await SignIn()).Send(HttpMethod.Post, "/sync/push", body));

    [Fact]
    public async Task Another_persons_row_with_the_same_id_is_never_read_or_changed()
    {
        var ada = await SignIn();
        var ben = await SignIn("ben@example.com", "2002");
        var item = ada.NewItem("Ada's");
        await ada.Push(item, ada.NewTimer());

        // The same answers as for ids that nobody has: a change alone is not a row, and a whole row is a new one.
        var guess = ben.Change("OneOffItem", item.Id, Start.AddMinutes(1), ("Title", "Ben's"));
        var known = await IsRefused(HttpStatusCode.BadRequest, SyncErrors.InvalidValue, await ben.TryPush(guess));
        var unknown = await IsRefused(HttpStatusCode.BadRequest, SyncErrors.InvalidValue, await ben.TryPush(guess with { Id = Guid.NewGuid() }));
        Assert.Equal(known with { Id = null }, unknown with { Id = null });
        Assert.Empty(await ben.Pull());

        await ben.Push(ben.NewItem("Ben's", Start.AddMinutes(1), item.Id), ben.NewTimer());
        await ada.Pull();
        await ben.Pull();

        Assert.Equal("Ada's", ada.Row<OneOffItem>(item.Id).Title);
        Assert.Equal("Ben's", ben.Row<OneOffItem>(item.Id).Title);
        Assert.Equal((2, 2), (ada.Rows.Count, ben.Rows.Count));
    }

    [Fact]
    public async Task Both_routes_need_an_access_token()
    {
        var browser = SignInTests.Browser(Server);
        var tokens = await SignInTests.Exchange(browser, await SignInTests.Code(browser));
        var access = SignInTests.Text(tokens, "access_token");
        string[] wrong = ["", "nonsense", access[..^4] + "AAAA", SignInTests.Text(tokens, "id_token"), SignInTests.Text(tokens, "refresh_token")];

        foreach (var token in wrong)
        {
            var device = new Device(browser, token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await device.Send(HttpMethod.Get, "/sync/pull?since=0")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await device.TryPush(device.NewItem("Call"))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/sync/pull?since=0", Cancel)).StatusCode);
        // The right token counts only in the header, not in the address or in a form.
        var inAddress = "?access_token=" + Uri.EscapeDataString(access);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/sync/pull" + inAddress + "&since=0", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync("/sync/push" + inAddress, null, Cancel)).StatusCode);
        using var form = new FormUrlEncodedContent([new("access_token", access)]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync("/sync/push", form, Cancel)).StatusCode);
        Assert.Empty(await new Device(browser, access).Pull());
    }

    [Fact]
    public async Task An_access_token_stops_working_when_its_sign_in_has_ended()
    {
        var browser = SignInTests.Browser(Server);
        var code = await SignInTests.Code(browser);
        var device = new Device(browser, SignInTests.Text(await SignInTests.Exchange(browser, code), "access_token"));
        await device.Pull();

        // Using a code twice ends the sign-in.
        await SignInTests.Exchange(browser, code, expected: HttpStatusCode.BadRequest);

        Assert.Equal(HttpStatusCode.Unauthorized, (await device.Send(HttpMethod.Get, "/sync/pull?since=0")).StatusCode);
    }

    [Theory]
    [InlineData("AllowedUser")]
    [InlineData("User")]
    public async Task A_person_taken_off_the_list_or_deleted_gets_no_data(string table)
    {
        var device = await SignIn();
        await device.Push(device.NewItem("Call"));

        await Sql(table == "User" ? $"""DELETE FROM "User" """ : (FormattableString)$"""DELETE FROM "AllowedUser" """);

        await IsRefused(HttpStatusCode.Forbidden, SyncErrors.NotAllowed, await device.Send(HttpMethod.Get, "/sync/pull?since=0"));
        await IsRefused(HttpStatusCode.Forbidden, SyncErrors.NotAllowed, await device.TryPush(device.NewItem("Another")));
        await Use(async context => Assert.Equal(1, await context.Set<OneOffItem>().CountAsync(Cancel)));
    }
}
