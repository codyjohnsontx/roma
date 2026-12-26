using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Roma.Server.Tests;

/// <summary>Whole sign-ins against the real server, its Google handler and Postgres. Only Google's own replies are fake.</summary>
public class SignInTests : PostgresDatabase
{
    private const string App = "http://127.0.0.1:49152/";
    private const string NotOpen = "Roma is not open for sign-up yet";
    private const string Verifier = "a-verifier-of-at-least-forty-three-characters-0123456789";

    private static readonly string Challenge = Base64UrlTextEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));

    private static HttpClient Browser(WebApplicationFactory<Program> server) =>
        server.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });

    private static string AuthorizeUrl(string redirectUri = App, string? challenge = null, string? method = "S256") =>
        QueryHelpers.AddQueryString("/connect/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = "roma-desktop",
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri,
            ["scope"] = "openid email offline_access",
            ["state"] = "app-state",
            // A null value is left out of the address.
            ["code_challenge"] = challenge switch { null => Challenge, "" => null, _ => challenge },
            ["code_challenge_method"] = method,
        });

    /// <summary>Goes from the app's address through Google and back, to the server's final answer.</summary>
    private static async Task<HttpResponseMessage> ThroughGoogle(HttpClient browser)
    {
        var toGoogle = await browser.GetAsync(AuthorizeUrl(), Cancel);
        var back = await browser.GetAsync(BackFromGoogle(toGoogle, ("code", FakeGoogle.Code)), Cancel);
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        return await browser.GetAsync(back.Headers.Location, Cancel);
    }

    private static string BackFromGoogle(HttpResponseMessage toGoogle, (string Name, string Value) answer)
    {
        Assert.Equal(HttpStatusCode.Redirect, toGoogle.StatusCode);
        Assert.Equal("accounts.google.com", toGoogle.Headers.Location!.Host);
        var query = Query(toGoogle);
        Assert.Equal("https://localhost/signin-google", query["redirect_uri"]);
        Assert.Equal("select_account", query["prompt"]);
        Assert.Equal("openid email", query["scope"]);
        return QueryHelpers.AddQueryString(query["redirect_uri"], new Dictionary<string, string?>
        {
            [answer.Name] = answer.Value,
            ["state"] = query["state"],
        });
    }

    private static Dictionary<string, string> Query(HttpResponseMessage redirect) =>
        QueryHelpers.ParseQuery(redirect.Headers.Location!.Query).ToDictionary(p => p.Key, p => p.Value.ToString());

    private static async Task<string> Code(HttpClient browser)
    {
        var reply = await ThroughGoogle(browser);
        Assert.Equal(HttpStatusCode.Redirect, reply.StatusCode);
        Assert.StartsWith(App, reply.Headers.Location!.ToString());
        var query = Query(reply);
        Assert.Equal("app-state", query["state"]);
        return query["code"];
    }

    private static async Task<JsonElement> Post(HttpClient client, string path, HttpStatusCode expected, params (string Name, string Value)[] form)
    {
        var fields = form.Append(("client_id", "roma-desktop")).ToDictionary(f => f.Item1, f => f.Item2);
        var reply = await client.PostAsync(path, new FormUrlEncodedContent(fields), Cancel);
        var body = await reply.Content.ReadAsStringAsync(Cancel);
        Assert.True(expected == reply.StatusCode, body);
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    private static Task<JsonElement> Exchange(HttpClient client, string code, string verifier = Verifier, HttpStatusCode expected = HttpStatusCode.OK) =>
        Post(client, "/connect/token", expected, ("grant_type", "authorization_code"), ("code", code), ("redirect_uri", App), ("code_verifier", verifier));

    private static Task<JsonElement> Refresh(HttpClient client, string token, HttpStatusCode expected = HttpStatusCode.OK) =>
        Post(client, "/connect/token", expected, ("grant_type", "refresh_token"), ("refresh_token", token));

    private static async Task RefreshIsRefused(HttpClient client, string token) =>
        Assert.Equal("invalid_grant", Text(await Refresh(client, token, HttpStatusCode.BadRequest), "error"));

    private static string Text(JsonElement reply, string name) => reply.GetProperty(name).GetString()!;

    private async Task<string> SignedInRefreshToken(HttpClient browser) =>
        Text(await Exchange(browser, await Code(browser)), "refresh_token");

    private static async Task IsRefusedWith(string message, HttpResponseMessage reply)
    {
        Assert.Equal(HttpStatusCode.Forbidden, reply.StatusCode);
        Assert.Null(reply.Headers.Location);
        Assert.Equal("text/html", reply.Content.Headers.ContentType!.MediaType);
        Assert.Contains($"<p>{message}", await reply.Content.ReadAsStringAsync(Cancel));
    }

    private async Task<List<User>> Users()
    {
        List<User> users = [];
        await Use(async context => users = await context.Set<User>().ToListAsync(Cancel));
        return users;
    }

    private Task Sql(FormattableString sql) => Use(context => context.Database.ExecuteSqlAsync(sql, Cancel));

    private void SetMode(string mode) => Server.Services.GetRequiredService<IConfiguration>()[Settings.SignUpMode] = mode;

    [Fact]
    public async Task A_person_on_the_list_gets_tokens_and_an_account()
    {
        var browser = Browser(Server);

        var tokens = await Exchange(browser, await Code(browser));

        Assert.Equal("Bearer", Text(tokens, "token_type"));
        Assert.InRange(tokens.GetProperty("expires_in").GetInt32(), 3590, 3600);
        Assert.NotEmpty(Text(tokens, "access_token"));
        Assert.NotEmpty(Text(tokens, "refresh_token"));
        var user = Assert.Single(await Users());
        Assert.Equal("1001", user.GoogleSubject);
        Assert.Equal(TestServer.Owner, user.Email);
        Assert.InRange(user.CreatedAtUtc, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(5));
        var identity = JsonSerializer.Deserialize<JsonElement>(Base64UrlTextEncoder.Decode(Text(tokens, "id_token").Split('.')[1]));
        Assert.Equal(user.Id.ToString(), Text(identity, "sub"));
        Assert.Equal(TestServer.Owner, Text(identity, "email"));
    }

    [Fact]
    public async Task A_person_added_in_sql_with_only_an_email_can_sign_in_whatever_its_case()
    {
        await Sql($"""INSERT INTO "AllowedUser" ("Email") VALUES ('Friend@Example.com')""");
        Google.Person = FakeGoogle.Someone("friend@example.COM");

        Assert.NotEmpty(await Code(Browser(Server)));
    }

    [Fact]
    public async Task A_person_not_on_the_list_sees_the_message_and_gets_no_account()
    {
        Google.Person = FakeGoogle.Someone("stranger@example.com");

        await IsRefusedWith(NotOpen, await ThroughGoogle(Browser(Server)));

        Assert.Empty(await Users());
    }

    [Fact]
    public async Task Changing_the_mode_applies_to_the_next_sign_in()
    {
        Google.Person = FakeGoogle.Someone("stranger@example.com");
        SetMode("Open");
        Assert.NotEmpty(await Code(Browser(Server)));
        Assert.Equal("stranger@example.com", Assert.Single(await Users()).Email);

        SetMode("AllowList");
        await IsRefusedWith(NotOpen, await ThroughGoogle(Browser(Server)));
    }

    [Theory]
    [InlineData("AllowList")]
    [InlineData("Open")]
    public async Task An_email_that_google_has_not_verified_is_refused_in_every_mode(string mode)
    {
        SetMode(mode);

        Google.Person = FakeGoogle.Someone(TestServer.Owner, verified: false);
        await IsRefusedWith("Google has not verified", await ThroughGoogle(Browser(Server)));

        Google.Person = new { sub = "1001", email = TestServer.Owner };
        await IsRefusedWith("Google has not verified", await ThroughGoogle(Browser(Server)));

        Assert.Empty(await Users());
    }

    [Fact]
    public async Task A_person_whose_google_email_changed_keeps_their_account()
    {
        await Code(Browser(Server));
        var before = Assert.Single(await Users());
        await Sql($"""INSERT INTO "AllowedUser" ("Email") VALUES ('new@example.com')""");
        Google.Person = FakeGoogle.Someone("new@example.com");

        await Code(Browser(Server));

        var after = Assert.Single(await Users());
        Assert.Equal(before.Id, after.Id);
        Assert.Equal("new@example.com", after.Email);
    }

    [Fact]
    public async Task A_person_refused_under_a_changed_email_cannot_refresh_an_older_sign_in()
    {
        var browser = Browser(Server);
        var token = await SignedInRefreshToken(browser);
        Google.Person = FakeGoogle.Someone("new@example.com");

        await IsRefusedWith(NotOpen, await ThroughGoogle(browser));

        await RefreshIsRefused(browser, token);
        Assert.Equal("new@example.com", Assert.Single(await Users()).Email);
    }

    [Fact]
    public async Task Every_sign_in_asks_google_again()
    {
        var browser = Browser(Server);
        await Code(browser);

        var again = await browser.GetAsync(AuthorizeUrl(), Cancel);

        Assert.Equal("accounts.google.com", again.Headers.Location!.Host);
    }

    [Fact]
    public async Task An_answer_from_google_counts_only_for_the_request_that_asked()
    {
        var browser = Browser(Server);
        var toGoogle = await browser.GetAsync(AuthorizeUrl(), Cancel);
        await browser.GetAsync(BackFromGoogle(toGoogle, ("code", FakeGoogle.Code)), Cancel);

        var other = await browser.GetAsync(AuthorizeUrl("http://127.0.0.1:50000/"), Cancel);

        Assert.Equal("accounts.google.com", other.Headers.Location!.Host);
    }

    [Fact]
    public async Task Cancelling_at_google_shows_a_page()
    {
        var browser = Browser(Server);
        var toGoogle = await browser.GetAsync(AuthorizeUrl(), Cancel);

        var reply = await browser.GetAsync(BackFromGoogle(toGoogle, ("error", "access_denied")), Cancel);

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        Assert.Contains("Sign-in did not finish", await reply.Content.ReadAsStringAsync(Cancel));
    }

    [Theory]
    [InlineData("", "S256")]
    [InlineData("", null)]
    [InlineData(Verifier, "plain")]
    [InlineData(Verifier, null)]
    public async Task A_request_without_an_s256_challenge_is_refused(string challenge, string? method)
    {
        var reply = await Browser(Server).GetAsync(AuthorizeUrl(challenge: challenge, method: method), Cancel);

        // With no PKCE at all the error goes to the app, otherwise the browser shows it.
        var answer = reply.Headers.Location?.ToString() ?? await reply.Content.ReadAsStringAsync(Cancel);
        Assert.Contains("invalid_request", answer);
        Assert.DoesNotContain("google", answer);
        Assert.DoesNotContain("code=", answer);
    }

    [Theory]
    [InlineData("another-verifier-of-at-least-forty-three-characters-01234", "invalid_grant")]
    [InlineData("", "invalid_request")]
    public async Task A_code_needs_the_verifier_it_was_made_for(string verifier, string error)
    {
        var browser = Browser(Server);

        var reply = await Exchange(browser, await Code(browser), verifier, HttpStatusCode.BadRequest);

        Assert.Equal(error, Text(reply, "error"));
    }

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("http://example.com:49152/")]
    [InlineData("http://127.0.0.1.example.com:49152/")]
    [InlineData("http://127.0.0.1@example.com:49152/")]
    [InlineData("http://192.168.1.5:49152/")]
    [InlineData("http://0.0.0.0:49152/")]
    [InlineData("https://127.0.0.1:49152/")]
    [InlineData("http://127.0.0.1:49152/elsewhere")]
    [InlineData("roma://callback")]
    public async Task Any_redirect_but_the_loopback_address_is_refused(string redirectUri)
    {
        var reply = await Browser(Server).GetAsync(AuthorizeUrl(redirectUri), Cancel);

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        Assert.Null(reply.Headers.Location);
    }

    [Fact]
    public async Task A_code_works_once_and_a_second_use_ends_the_sign_in()
    {
        var browser = Browser(Server);
        var code = await Code(browser);
        var token = Text(await Exchange(browser, code), "refresh_token");

        Assert.Equal("invalid_grant", Text(await Exchange(browser, code, expected: HttpStatusCode.BadRequest), "error"));

        await RefreshIsRefused(browser, token);
    }

    [Fact]
    public async Task A_refresh_token_works_once_and_a_second_use_ends_the_sign_in()
    {
        var browser = Browser(Server);
        var first = await SignedInRefreshToken(browser);
        var second = Text(await Refresh(browser, first), "refresh_token");
        var third = Text(await Refresh(browser, second), "refresh_token");
        Assert.Equal(3, new HashSet<string> { first, second, third }.Count);

        await RefreshIsRefused(browser, second);

        await RefreshIsRefused(browser, third);
    }

    [Fact]
    public async Task Ending_one_sign_in_leaves_the_others_alone()
    {
        var browser = Browser(Server);
        var laptop = await SignedInRefreshToken(browser);
        var desktop = await SignedInRefreshToken(browser);

        await Post(browser, "/connect/revoke", HttpStatusCode.OK, ("token", laptop), ("token_type_hint", "refresh_token"));

        await RefreshIsRefused(browser, laptop);
        await Refresh(browser, desktop);
    }

    [Fact]
    public async Task A_person_taken_off_the_list_can_neither_refresh_nor_sign_in()
    {
        var browser = Browser(Server);
        var token = await SignedInRefreshToken(browser);
        var code = await Code(browser);

        await Sql($"""DELETE FROM "AllowedUser" """);

        await RefreshIsRefused(browser, token);
        Assert.Equal("invalid_grant", Text(await Exchange(browser, code, expected: HttpStatusCode.BadRequest), "error"));
        await IsRefusedWith(NotOpen, await ThroughGoogle(browser));
    }

    [Fact]
    public async Task A_deleted_account_cannot_refresh()
    {
        var browser = Browser(Server);
        var token = await SignedInRefreshToken(browser);

        await Sql($"""DELETE FROM "User" """);

        await RefreshIsRefused(browser, token);
    }

    [Fact]
    public async Task A_sign_in_survives_a_server_restart()
    {
        var token = await SignedInRefreshToken(Browser(Server));

        await using var restarted = NewServer();

        await Refresh(Browser(restarted), token);
    }

    [Fact]
    public async Task Sign_in_needs_https()
    {
        var reply = await Server.CreateClient(new() { AllowAutoRedirect = false }).GetAsync(AuthorizeUrl(), Cancel);

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        Assert.Null(reply.Headers.Location);
    }

    [Fact]
    public async Task Migrating_again_keeps_the_list_and_puts_the_owner_back()
    {
        await Sql($"""UPDATE "AllowedUser" SET "Email" = 'friend@example.com'""");

        await Use(context => context.Database.MigrateAsync(Cancel));
        await Use(context => context.Database.MigrateAsync(Cancel));

        await Use(async context => Assert.Equal(
            ["friend@example.com", TestServer.Owner],
            await context.Set<AllowedUser>().Select(a => a.Email).Order().ToListAsync(Cancel)));
    }

    [Fact]
    public async Task The_list_holds_an_email_once_whatever_its_case()
    {
        await Sql($"""UPDATE "AllowedUser" SET "Email" = upper("Email")""");

        await Use(context => context.Database.MigrateAsync(Cancel));

        await Use(async context => Assert.Equal(
            TestServer.Owner.ToUpperInvariant(), (await context.Set<AllowedUser>().SingleAsync(Cancel)).Email));
        var error = await Assert.ThrowsAsync<PostgresException>(() => Sql($"""INSERT INTO "AllowedUser" ("Email") VALUES ({TestServer.Owner})"""));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
    }

    [Fact]
    public async Task Spaces_around_the_owner_setting_do_not_count()
    {
        await Sql($"""DELETE FROM "AllowedUser" """);
        Server.Services.GetRequiredService<IConfiguration>()[Settings.OwnerEmail] = $" {TestServer.Owner} ";

        await Use(context => context.Database.MigrateAsync(Cancel));

        Assert.NotEmpty(await Code(Browser(Server)));
    }

    [Fact]
    public async Task The_database_can_go_back_to_before_sign_in_and_forward_again()
    {
        await Use(context => context.Database.MigrateAsync("20261224100851_InitialCreate", Cancel));
        await Use(async context => Assert.Equal(
            ["20261224100851_InitialCreate"], await context.Database.GetAppliedMigrationsAsync(Cancel)));

        await Use(context => context.Database.MigrateAsync(Cancel));

        Assert.NotEmpty(await Code(Browser(Server)));
    }
}
