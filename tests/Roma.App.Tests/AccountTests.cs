using System.Net;
using System.Reflection;
using Roma.App.SignIn;
using Roma.Core.Tests;
using Xunit;

namespace Roma.App.Tests;

/// <summary>Signing in, refreshing and signing out, against a fake server, a fake browser and a fake keyring.</summary>
public sealed class AccountTests
{
    private readonly FakeServer _server = new();
    private readonly FakeTokenStore _store = new();
    private readonly TestClock _clock = TestClock.At(2026, 12, 22);

    private Account NewAccount(Func<Uri, Task<bool>>? browser = null) =>
        new(new SignInServer(FakeServer.Address, _server), _store, _clock, browser ?? _server.Browser);

    private async Task<Account> SignedIn()
    {
        var account = NewAccount();
        await account.SignIn();
        Assert.True(account.IsSignedIn, account.Message);
        return account;
    }

    /// <summary>A copy of the app that starts with what is in the store.</summary>
    private async Task<Account> Restarted()
    {
        var account = NewAccount();
        await account.Start();
        return account;
    }

    private void AccessTokenRunsOut() => _clock.Advance(TimeSpan.FromMinutes(59.5));

    private static async Task Until(Func<bool> done)
    {
        var limit = Task.Delay(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        while (!done())
        {
            Assert.False(limit.IsCompleted, "Waited too long.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Signing_in_keeps_the_refresh_token_and_shows_the_email_the_server_gave()
    {
        var account = await SignedIn();

        Assert.Equal(FakeServer.Person, account.Email);
        Assert.Null(account.Message);
        Assert.False(account.HasNotice);
        Assert.Contains(_server.RefreshToken!, _store.Text);
        Assert.Equal(["/connect/token"], _server.Requests);
        Assert.StartsWith("access-", await account.GetAccessToken());
        Assert.Equal(0, _server.Refreshes);
    }

    [Fact]
    public async Task Without_an_email_from_the_server_none_is_shown()
    {
        _server.Email = null;

        var account = await SignedIn();

        Assert.Null(account.Email);
        Assert.Equal("Account, signed in", account.MenuName);
    }

    [Fact]
    public async Task Each_sign_in_has_its_own_state_and_challenge()
    {
        var pages = new List<Uri>();
        var account = NewAccount(page =>
        {
            pages.Add(page);
            return Task.FromResult(false);
        });

        await account.SignIn();
        Assert.Equal("Roma could not open your browser.", account.Message);
        Assert.True(account.HasNotice);
        await account.SignIn();

        var queries = pages.Select(p => System.Web.HttpUtility.ParseQueryString(p.Query)).ToList();
        Assert.NotEqual(queries[0]["state"], queries[1]["state"]);
        Assert.NotEqual(queries[0]["code_challenge"], queries[1]["code_challenge"]);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task Cancelling_ends_the_wait_and_closes_the_port()
    {
        Uri? back = null;
        var account = NewAccount(page =>
        {
            back = _server.Approve(page);
            return Task.FromResult(true);
        });
        var signingIn = account.SignIn();
        await Until(() => back is not null);
        Assert.True(account.IsSigningIn);

        account.CancelSignIn();
        await signingIn;

        Assert.True(account.IsSignedOut);
        Assert.Null(account.Message);
        using var browser = new HttpClient();
        await Assert.ThrowsAsync<HttpRequestException>(() => browser.GetAsync(back, TestContext.Current.CancellationToken));
        Assert.Empty(_server.Requests);
        Assert.Null(_store.Text);
    }

    [Fact]
    public async Task Cancelling_while_the_server_wakes_up_signs_nobody_in()
    {
        _server.Hold = new TaskCompletionSource();
        var account = NewAccount();
        var signingIn = account.SignIn();
        await Until(() => _server.Requests.Count == 1);
        Assert.Contains("a minute to wake up", account.Progress);

        account.CancelSignIn();
        await signingIn;

        Assert.True(account.IsSignedOut);
        Assert.Null(account.Message);
        Assert.Null(_store.Text);
    }

    [Fact]
    public async Task A_sign_in_that_takes_too_long_ends_by_itself()
    {
        var opened = false;
        var account = NewAccount(_ => Task.FromResult(opened = true));
        var signingIn = account.SignIn();
        await Until(() => opened);

        _clock.Advance(Account.SignInLimit);
        await signingIn;

        Assert.True(account.IsSignedOut);
        Assert.Equal("The sign-in was not finished within 5 minutes. Try again.", account.Message);
    }

    [Fact]
    public async Task A_sign_in_the_server_refuses_or_cannot_finish_says_so()
    {
        var account = NewAccount();
        _server.Answers["/connect/token"] = (HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
        await account.SignIn();
        Assert.Equal("The server did not accept the sign-in. Try again.", account.Message);

        _server.Answers["/connect/token"] = (HttpStatusCode.OK, """{"access_token":"access"}""");
        await account.SignIn();
        Assert.Equal("The server has a problem right now (its answer was 200).", account.Message);

        _server.Offline.Add("*");
        await account.SignIn();
        Assert.Equal("Roma could not reach the server.", account.Message);
        Assert.True(account.IsSignedOut);
        Assert.Null(_store.Text);
    }

    [Fact]
    public async Task A_restart_is_still_signed_in_and_refreshes_once()
    {
        await SignedIn();
        var before = _server.RefreshToken;

        var account = await Restarted();

        Assert.True(account.IsSignedIn);
        Assert.Equal(FakeServer.Person, account.Email);
        Assert.Null(account.Message);
        Assert.Equal(1, _server.Refreshes);
        Assert.NotEqual(before, _server.RefreshToken);
        Assert.Contains(_server.RefreshToken!, _store.Text);
        // The server is awake before the token is sent.
        Assert.Equal(["/health", "/connect/token"], _server.Requests.Skip(1));
    }

    [Fact]
    public async Task Starting_with_nobody_signed_in_asks_the_server_nothing()
    {
        var account = await Restarted();

        Assert.True(account.IsSignedOut);
        Assert.False(account.HasNotice);
        Assert.Null(await account.GetAccessToken());
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task Many_callers_at_once_share_one_refresh()
    {
        var account = await SignedIn();
        AccessTokenRunsOut();

        var tokens = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(account.GetAccessToken)));

        Assert.Equal(1, _server.Refreshes);
        Assert.StartsWith("access-", Assert.Single(tokens.Distinct()));
    }

    [Fact]
    public async Task Two_copies_of_Roma_never_send_the_same_refresh_token()
    {
        await SignedIn();
        var copies = new[] { NewAccount(), NewAccount() };

        await Task.WhenAll(copies.Select(c => c.Start()));
        AccessTokenRunsOut();
        await Task.WhenAll(copies.Select(c => c.GetAccessToken()));

        Assert.All(copies, c => Assert.True(c.IsSignedIn));
        Assert.Equal(4, _server.Refreshes);
        Assert.Contains(_server.RefreshToken!, _store.Text);
    }

    [Fact]
    public async Task The_new_refresh_token_is_saved_before_the_access_token_is_given_out()
    {
        var account = await SignedIn();
        AccessTokenRunsOut();
        var answer = _server.Hold = new TaskCompletionSource();
        var refreshing = account.GetAccessToken();
        // The sign-in's token request, then the one that wakes the server, then the refresh itself.
        await Until(() => _server.Requests.Count == 3);
        using var keyring = _store.HoldRead = new ManualResetEventSlim();
        answer.SetResult();
        await Until(() => _server.Refreshes == 1);

        // The server has answered, and the keyring is slow to take the new token.
        await Task.WhenAny(refreshing, Task.Delay(100, TestContext.Current.CancellationToken));
        var isGivenOut = refreshing.IsCompleted;
        keyring.Set();

        Assert.False(isGivenOut);
        Assert.NotNull(await refreshing);
        Assert.Contains(_server.RefreshToken!, _store.Text);
        Assert.Equal(2, _store.Written.Count);
    }

    [Fact]
    public async Task Offline_the_person_stays_signed_in_and_no_token_is_sent()
    {
        await SignedIn();
        _server.Offline.Add("*");

        var account = await Restarted();

        Assert.True(account.IsSignedIn);
        Assert.Equal(FakeServer.Person, account.Email);
        Assert.Equal("Roma could not reach the server. Your list still works on this computer.", account.Message);
        Assert.False(account.HasNotice);
        Assert.Equal(0, _server.Refreshes);

        _server.Offline.Clear();
        Assert.NotNull(await account.GetAccessToken());
        Assert.Null(account.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "<html>Bad gateway</html>")]
    [InlineData(HttpStatusCode.TooManyRequests, "")]
    [InlineData(HttpStatusCode.InternalServerError, """{"error":"server_error"}""")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"invalid_request"}""")]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":"invalid_client"}""")]
    [InlineData(HttpStatusCode.TemporaryRedirect, "")]
    [InlineData(HttpStatusCode.OK, "<html>Starting</html>")]
    [InlineData(HttpStatusCode.OK, "[]")]
    public async Task Trouble_at_the_server_is_not_a_refusal(HttpStatusCode status, string body)
    {
        var account = await SignedIn();
        var saved = _store.Text;
        AccessTokenRunsOut();
        _server.Answers["/connect/token"] = (status, body);

        Assert.Null(await account.GetAccessToken());

        Assert.True(account.IsSignedIn);
        Assert.Equal(saved, _store.Text);
        Assert.StartsWith($"The server has a problem right now (its answer was {(int)status}).", account.Message);
    }

    [Fact]
    public async Task A_lost_reply_is_explained_and_only_the_refusal_after_it_asks_for_a_new_sign_in()
    {
        var account = await SignedIn();
        AccessTokenRunsOut();
        _server.LoseReply.Add("/connect/token");

        Assert.Null(await account.GetAccessToken());

        Assert.True(account.IsSignedIn);
        Assert.Equal("The connection to the server was lost before its answer arrived. Your list still works on this computer.", account.Message);

        _server.LoseReply.Clear();
        Assert.Null(await account.GetAccessToken());

        Assert.True(account.IsSignedOut);
        Assert.True(account.HasNotice);
        Assert.Equal("Your sign-in has ended. Sign in again to use your account. Your list is still on this computer.", account.Message);
        Assert.Null(_store.Text);
    }

    [Fact]
    public async Task Signing_out_clears_this_computer_and_ends_the_sign_in_on_the_server()
    {
        var account = await SignedIn();

        await account.SignOut();

        Assert.True(account.IsSignedOut);
        Assert.Null(account.Email);
        Assert.Null(account.Message);
        Assert.Null(_store.Text);
        Assert.Null(_server.RefreshToken);
        Assert.Null(await account.GetAccessToken());
        Assert.True((await Restarted()).IsSignedOut);
    }

    [Fact]
    public async Task Signing_out_offline_clears_this_computer_and_says_what_is_left()
    {
        var account = await SignedIn();
        _server.Offline.Add("*");

        await account.SignOut();

        Assert.True(account.IsSignedOut);
        Assert.Null(_store.Text);
        Assert.StartsWith("You are signed out on this computer. Roma could not tell the server", account.Message);
    }

    [Fact]
    public async Task Signing_out_during_a_refresh_leaves_no_token_behind()
    {
        var account = await SignedIn();
        AccessTokenRunsOut();
        _server.Hold = new TaskCompletionSource();
        var refreshing = account.GetAccessToken();
        await Until(() => _server.Requests.Count(r => r == "/connect/token") == 2);

        await account.SignOut();
        Assert.True(account.IsSignedOut);
        _server.RestoreAfterRevoke();
        _server.Hold.SetResult();

        Assert.Null(await refreshing);
        Assert.True(account.IsSignedOut);
        Assert.Null(_store.Text);
        Assert.Null(_server.RefreshToken);
    }

    [Fact]
    public async Task Signing_out_in_one_copy_reaches_the_other_at_its_next_refresh()
    {
        var first = await SignedIn();
        var second = await Restarted();

        await first.SignOut();
        AccessTokenRunsOut();

        Assert.Null(await second.GetAccessToken());
        Assert.True(second.IsSignedOut);
        Assert.False(second.HasNotice);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Signing_out_in_one_copy_during_a_refresh_in_another_signs_out_both(bool isRefreshAccepted)
    {
        var first = await SignedIn();
        var refreshing = await HeldRefresh(first);
        var second = NewAccount();
        var starting = second.Start();
        await Until(() => second.IsSignedIn);

        await second.SignOut();
        if (isRefreshAccepted)
        {
            _server.RestoreAfterRevoke();
        }

        _server.Hold!.SetResult();

        Assert.Null(await refreshing);
        await starting;
        Assert.True(first.IsSignedOut);
        Assert.False(first.HasNotice);
        Assert.Null(_store.Text);
        Assert.Null(_server.RefreshToken);
    }

    [Fact]
    public async Task Signing_out_while_another_copy_saves_its_new_token_clears_that_one()
    {
        await SignedIn();
        var store = new HookedStore(_store);
        var refreshing = NewAccount(store);
        await refreshing.Start();
        var signingOut = NewAccount(store);
        await signingOut.Start();
        AccessTokenRunsOut();
        Task? signOut = null;
        store.BeforeWrite = () =>
        {
            store.BeforeWrite = null;
            signOut = signingOut.SignOut();
            Assert.True(SpinWait.SpinUntil(() => signOut.IsCompleted || store.IsLockRefused, TimeSpan.FromSeconds(20)));
        };

        await refreshing.GetAccessToken();
        await signOut!;

        Assert.True(signingOut.IsSignedOut);
        Assert.Null(signingOut.Message);
        Assert.Null(_store.Text);
        Assert.Null(_server.RefreshToken);
    }

    [Fact]
    public async Task Without_the_right_to_lock_the_store_the_app_starts_and_can_sign_out()
    {
        await SignedIn();
        var account = NewAccount(new HookedStore(_store) { CannotLock = true });

        await account.Start();

        Assert.True(account.IsSignedIn);
        Assert.Equal("Roma could not use this computer's password storage (keyring). Your list still works on this computer.", account.Message);
        Assert.Equal(0, _server.Refreshes);
        await account.SignOut();
        Assert.True(account.IsSignedOut);
        Assert.Null(_store.Text);
        Assert.Null(_server.RefreshToken);
    }

    [Fact]
    public async Task An_access_token_ages_while_the_keyring_waits_to_be_unlocked()
    {
        var store = new HookedStore(_store) { BeforeWrite = () => _clock.Advance(TimeSpan.FromMinutes(30)) };
        var account = NewAccount(store);
        await account.SignIn();
        _clock.Advance(TimeSpan.FromMinutes(29.5));

        Assert.NotNull(await account.GetAccessToken());
        Assert.Equal(1, _server.Refreshes);

        _clock.Advance(TimeSpan.FromMinutes(29.5));
        await account.GetAccessToken();
        Assert.Equal(2, _server.Refreshes);
    }

    private Account NewAccount(ITokenStore store) => new(new SignInServer(FakeServer.Address, _server), store, _clock, _server.Browser);

    /// <summary>The fake keyring with more ways to get in the way.</summary>
    private sealed class HookedStore(FakeTokenStore store) : ITokenStore
    {
        public Action? BeforeWrite { get; set; }
        public bool CannotLock { get; init; }
        public bool IsLockRefused { get; private set; }

        public string? Read() => store.Read();

        public void Write(string text)
        {
            BeforeWrite?.Invoke();
            store.Write(text);
        }

        public void Clear() => store.Clear();

        public IDisposable? TryLock()
        {
            var held = CannotLock ? throw new TokenStoreException() : store.TryLock();
            IsLockRefused |= held is null;
            return held;
        }
    }

    [Fact]
    public async Task A_refresh_that_waited_for_another_copy_leaves_a_sign_in_that_has_begun_since_alone()
    {
        Func<Uri, Task<bool>> browser = _server.Browser;
        var account = NewAccount(page => browser(page));
        await account.SignIn();
        AccessTokenRunsOut();
        var otherCopy = _store.TryLock()!;
        var refreshing = account.GetAccessToken();
        Assert.False(refreshing.IsCompleted);
        Assert.Equal(["/connect/token"], _server.Requests);

        await account.SignOut();
        browser = _ => Task.FromResult(true);
        var signingIn = account.SignIn();
        otherCopy.Dispose();

        Assert.Null(await refreshing);
        Assert.True(account.IsSigningIn);
        account.CancelSignIn();
        await signingIn;
        Assert.True(account.IsSignedOut);
    }

    [Fact]
    public async Task A_refresh_that_waited_for_another_copy_does_not_use_up_the_token_of_a_newer_sign_in()
    {
        var account = await SignedIn();
        AccessTokenRunsOut();
        var otherCopy = _store.TryLock()!;
        var refreshing = account.GetAccessToken();
        Assert.False(refreshing.IsCompleted);
        Assert.Equal(["/connect/token"], _server.Requests);

        await account.SignOut();
        await account.SignIn();
        var newer = _server.RefreshToken!;
        otherCopy.Dispose();

        Assert.Null(await refreshing);
        Assert.True(account.IsSignedIn);
        Assert.Equal(0, _server.Refreshes);
        Assert.Equal(newer, _server.RefreshToken);
        Assert.Contains(newer, _store.Text);
        AccessTokenRunsOut();
        Assert.NotNull(await account.GetAccessToken());
    }

    /// <summary>A sign-out that waits for the server until the returned source is completed. Later ones do not wait.</summary>
    private async Task<(Task SigningOut, TaskCompletionSource Answer)> HeldSignOut(Account account)
    {
        var answer = _server.HoldRevoke = new TaskCompletionSource();
        var signingOut = account.SignOut();
        await Until(() => _server.Requests.Contains("/connect/revoke"));
        _server.HoldRevoke = null;
        return (signingOut, answer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_sign_out_that_ends_late_leaves_a_newer_sign_in_alone(bool serverFails)
    {
        var account = await SignedIn();
        _store.CannotClear = true;
        var (first, answer) = await HeldSignOut(account);
        _store.CannotClear = false;
        await account.SignOut();
        await account.SignIn();
        var newer = _server.RefreshToken!;

        if (serverFails)
        {
            _server.Answers["/connect/revoke"] = (HttpStatusCode.InternalServerError, "");
        }

        answer.SetResult();
        await first;

        Assert.True(account.IsSignedIn);
        Assert.Null(account.Message);
        Assert.Equal(newer, _server.RefreshToken);
        Assert.Contains(newer, _store.Text);
    }

    [Fact]
    public async Task A_failed_sign_out_that_ends_late_does_not_stop_a_sign_in_that_has_begun()
    {
        Func<Uri, Task<bool>> browser = _server.Browser;
        var account = NewAccount(page => browser(page));
        await account.SignIn();
        _store.CannotClear = true;
        var (first, answer) = await HeldSignOut(account);
        _store.CannotClear = false;
        await account.SignOut();
        browser = _ => Task.FromResult(true);
        var signingIn = account.SignIn();

        answer.SetResult();
        await first;

        Assert.True(account.IsSigningIn);
        account.CancelSignIn();
        await signingIn;
    }

    [Fact]
    public async Task A_second_sign_out_that_ends_late_does_not_stop_a_sign_in_that_has_begun()
    {
        Func<Uri, Task<bool>> browser = _server.Browser;
        var account = NewAccount(page => browser(page));
        await account.SignIn();
        var screen = new HeldThread();
        var late = screen.Begin(account.SignOut, _store);
        await Until(() => screen.IsWaiting);
        await account.SignOut();
        browser = _ => Task.FromResult(true);
        var signingIn = account.SignIn();

        await Until(() =>
        {
            screen.RunWaiting();
            return late.IsCompleted;
        });
        await late;

        Assert.True(account.IsSigningIn);
        account.CancelSignIn();
        await signingIn;
    }

    [Fact]
    public async Task A_sign_out_the_server_did_not_hear_of_does_not_replace_a_newer_message()
    {
        Func<Uri, Task<bool>> browser = _server.Browser;
        var account = NewAccount(page => browser(page));
        await account.SignIn();
        var (signingOut, answer) = await HeldSignOut(account);
        browser = _ => Task.FromResult(false);
        await account.SignIn();

        _server.Answers["/connect/revoke"] = (HttpStatusCode.InternalServerError, "");
        answer.SetResult();
        await signingOut;

        Assert.Equal("Roma could not open your browser.", account.Message);
    }

    [Fact]
    public async Task A_refresh_that_fails_late_says_nothing_about_a_newer_sign_in()
    {
        var account = await SignedIn();
        var refreshing = await HeldRefresh(account);
        var answer = _server.Hold!;
        _server.Hold = null;
        await account.SignOut();
        await account.SignIn();

        _server.Answers["/connect/token"] = (HttpStatusCode.InternalServerError, "");
        answer.SetResult();

        Assert.Null(await refreshing);
        Assert.True(account.IsSignedIn);
        Assert.Null(account.Message);
        Assert.False(account.CanTryAgain);
    }

    [Fact]
    public async Task Without_a_keyring_the_sign_in_lasts_until_Roma_closes()
    {
        _store.CannotRead = _store.CannotWrite = _store.CannotClear = true;
        var account = await Restarted();
        Assert.True(account.IsSignedOut);
        Assert.False(account.HasNotice);
        Assert.Contains("only until you close Roma", account.StoreNote);

        await account.SignIn();
        Assert.True(account.IsSignedIn);
        AccessTokenRunsOut();
        Assert.NotNull(await account.GetAccessToken());

        Assert.Contains("only until you close Roma", account.StoreNote);
        Assert.Empty(_store.Written);
        Assert.True((await Restarted()).IsSignedOut);
    }

    [Fact]
    public async Task A_keyring_that_stops_taking_the_new_token_does_not_keep_the_used_one()
    {
        var account = await SignedIn();
        AccessTokenRunsOut();
        _store.CannotWrite = true;

        Assert.NotNull(await account.GetAccessToken());

        Assert.True(account.IsSignedIn);
        Assert.NotNull(account.StoreNote);
        Assert.Null(_store.Text);
        AccessTokenRunsOut();
        Assert.NotNull(await account.GetAccessToken());
    }

    [Fact]
    public async Task A_keyring_that_cannot_be_cleared_is_not_called_signed_out_unless_the_server_ended_it()
    {
        var account = await SignedIn();
        _store.CannotClear = true;
        _server.Offline.Add("*");

        await account.SignOut();
        Assert.True(account.IsSignedIn);
        Assert.Contains("you are still signed in. Press Sign out", account.Message);
        Assert.False(account.CanTryAgain);

        _server.Offline.Clear();
        await account.SignOut();
        Assert.True(account.IsSignedOut);
        Assert.Null(_server.RefreshToken);
    }

    [Fact]
    public async Task A_keyring_that_can_be_cleared_but_not_read_does_not_stop_a_sign_out()
    {
        var account = await SignedIn();
        _store.CannotRead = true;

        await account.SignOut();

        Assert.True(account.IsSignedOut);
        Assert.Null(_store.Text);
        Assert.StartsWith("You are signed out on this computer. Roma could not tell the server", account.Message);
    }

    [Fact]
    public async Task No_refresh_starts_while_a_sign_out_waits_for_the_server()
    {
        var account = await SignedIn();
        AccessTokenRunsOut();
        _store.CannotClear = true;
        var (signingOut, answer) = await HeldSignOut(account);

        Assert.Null(await account.GetAccessToken());

        Assert.Equal(0, _server.Refreshes);
        answer.SetResult();
        await signingOut;
        Assert.True(account.IsSignedOut);
        Assert.Null(_server.RefreshToken);
    }

    [Fact]
    public async Task After_a_sign_out_that_did_not_work_the_sign_in_can_be_refreshed_again()
    {
        var account = await SignedIn();
        AccessTokenRunsOut();
        _store.CannotClear = true;
        _server.Offline.Add("*");
        await account.SignOut();
        Assert.True(account.IsSignedIn);

        _server.Offline.Clear();

        Assert.NotNull(await account.GetAccessToken());
    }

    /// <summary>A refresh whose answer the server holds back until <see cref="FakeServer.Hold"/> is released.</summary>
    private async Task<Task<string?>> HeldRefresh(Account account)
    {
        AccessTokenRunsOut();
        _server.Hold = new TaskCompletionSource();
        var refreshing = account.GetAccessToken();
        await Until(() => _server.Requests.Count(r => r == "/connect/token") == 2);
        return refreshing;
    }

    [Fact]
    public async Task A_keyring_that_locks_during_a_refresh_does_not_lose_the_new_token()
    {
        var account = await SignedIn();
        var refreshing = await HeldRefresh(account);

        _store.CannotRead = true;
        _server.Hold!.SetResult();

        Assert.NotNull(await refreshing);
        Assert.Null(account.Message);
        Assert.Contains("only until you close Roma", account.StoreNote);
        Assert.Null(_store.Text);
        AccessTokenRunsOut();
        Assert.NotNull(await account.GetAccessToken());
    }

    [Fact]
    public async Task Signing_out_during_a_refresh_wins_when_the_keyring_locks_after_it()
    {
        var account = await SignedIn();
        var refreshing = await HeldRefresh(account);

        await account.SignOut();
        _server.RestoreAfterRevoke();
        _store.CannotRead = true;
        _server.Hold!.SetResult();

        Assert.Null(await refreshing);
        Assert.True(account.IsSignedOut);
        Assert.Null(account.Message);
        Assert.Null(account.StoreNote);
        Assert.Null(_store.Text);
        Assert.Null(_server.RefreshToken);
    }

    [Fact]
    public async Task Signing_out_during_a_refresh_wins_when_the_keyring_cannot_be_cleared()
    {
        var account = await SignedIn();
        var saved = _store.Text;
        var refreshing = await HeldRefresh(account);

        _store.CannotClear = true;
        await account.SignOut();
        Assert.True(account.IsSignedOut);
        _server.RestoreAfterRevoke();
        _server.Hold!.SetResult();

        Assert.Null(await refreshing);
        Assert.True(account.IsSignedOut);
        Assert.Null(account.Email);
        Assert.Equal(saved, _store.Text);
        Assert.Null(_server.RefreshToken);
    }

    /// <summary>Signed in for this run only, with an earlier sign-in in a keyring that was locked at the start.</summary>
    private async Task<(Account Account, string Earlier)> SignedInOverALockedKeyring()
    {
        await SignedIn();
        var earlier = _server.RefreshToken!;
        _store.CannotRead = _store.CannotClear = true;
        var account = await Restarted();
        await account.SignIn();
        Assert.True(account.IsSignedIn, account.Message);
        Assert.Contains(earlier, _store.Text);
        return (account, earlier);
    }

    [Fact]
    public async Task A_sign_in_saved_while_the_start_finds_the_keyring_locked_is_kept()
    {
        _store.CannotRead = true;
        var account = NewAccount();
        var screen = new HeldThread();
        var starting = screen.Begin(account.Start, _store);

        // The keyring has refused, and the start has not heard of it yet.
        await Until(() => screen.IsWaiting);
        await account.SignIn();
        Assert.True(account.IsSignedIn, account.Message);
        await Until(() =>
        {
            screen.RunWaiting();
            return starting.IsCompleted;
        });
        await starting;

        AccessTokenRunsOut();
        Assert.NotNull(await account.GetAccessToken());
        Assert.True(account.IsSignedIn);
        await account.SignOut();
        Assert.Null(_server.RefreshToken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_saved_sign_in_found_during_a_new_one_is_used_when_the_new_one_does_not_finish(bool isCancelled)
    {
        await SignedIn();
        var browser = new TaskCompletionSource<bool>();
        var account = NewAccount(_ => browser.Task);
        var screen = new HeldThread();
        var starting = screen.Begin(account.Start, _store);
        await Until(() => screen.IsWaiting);
        var signingIn = account.SignIn();
        await Until(() =>
        {
            screen.RunWaiting();
            return starting.IsCompleted;
        });
        await starting;
        Assert.True(account.IsSigningIn);

        if (isCancelled)
        {
            account.CancelSignIn();
        }

        browser.SetResult(isCancelled);
        await signingIn;

        Assert.True(account.IsSignedIn);
        Assert.Equal(FakeServer.Person, account.Email);
        Assert.Null(account.Message);
        Assert.Contains(_server.RefreshToken!, _store.Text);
        await account.SignOut();
        Assert.Null(_store.Text);
        Assert.Null(_server.RefreshToken);
    }

    /// <summary>A screen's thread that is busy: what is sent to it waits until the test lets it run.</summary>
    private sealed class HeldThread : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback Run, object? State)> _waiting = new();

        public bool IsWaiting => !_waiting.IsEmpty;

        public override void Post(SendOrPostCallback d, object? state) => _waiting.Enqueue((d, state));

        /// <summary>Begins the work. The store answers only after that, so the work always has to come back to this thread.</summary>
        public Task Begin(Func<Task> work, FakeTokenStore store)
        {
            var before = Current;
            SetSynchronizationContext(this);
            var hold = store.HoldRead = new ManualResetEventSlim();
            try
            {
                return work();
            }
            finally
            {
                store.HoldRead = null;
                hold.Set();
                SetSynchronizationContext(before);
            }
        }

        public void RunWaiting()
        {
            var before = Current;
            SetSynchronizationContext(this);
            try
            {
                while (_waiting.TryDequeue(out var next))
                {
                    next.Run(next.State);
                }
            }
            finally
            {
                SetSynchronizationContext(before);
            }
        }
    }

    [Fact]
    public async Task Signing_in_after_the_keyring_was_locked_clears_the_earlier_sign_in()
    {
        await SignedIn();
        _store.CannotRead = true;
        var account = await Restarted();
        Assert.NotNull(_store.Text);
        _store.CannotRead = false;

        await account.SignIn();

        Assert.True(account.IsSignedIn);
        Assert.Null(_store.Text);
    }

    [Fact]
    public async Task Signing_out_after_the_keyring_was_locked_ends_the_earlier_sign_in_too()
    {
        var (account, earlier) = await SignedInOverALockedKeyring();
        var current = _server.RefreshToken!;
        _store.CannotRead = _store.CannotClear = false;

        await account.SignOut();

        Assert.True(account.IsSignedOut);
        Assert.Null(account.Message);
        Assert.Null(_store.Text);
        Assert.Equal([current, earlier], _server.Revoked);
        Assert.True((await Restarted()).IsSignedOut);
    }

    [Fact]
    public async Task Signing_out_with_the_keyring_still_locked_does_not_call_this_computer_clean()
    {
        var (account, _) = await SignedInOverALockedKeyring();

        await account.SignOut();

        Assert.True(account.IsSignedOut);
        Assert.Null(_server.RefreshToken);
        Assert.Contains("could not check this computer's password storage", account.Message);
        Assert.DoesNotContain("signed out on this computer", account.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_earlier_sign_in_that_can_only_be_read_is_ended_on_the_server(bool offline)
    {
        var (account, earlier) = await SignedInOverALockedKeyring();
        _store.CannotRead = false;
        if (offline)
        {
            _server.Offline.Add("*");
        }

        await account.SignOut();

        Assert.True(account.IsSignedOut);
        Assert.Equal(!offline, _server.Revoked.Contains(earlier));
        Assert.Equal(offline, account.Message?.Contains("could not check this computer's password storage", StringComparison.Ordinal) ?? false);
    }

    [Fact]
    public async Task A_used_token_the_keyring_kept_is_cleared_when_signing_out()
    {
        var account = await SignedIn();
        AccessTokenRunsOut();
        _store.CannotWrite = _store.CannotClear = true;
        Assert.NotNull(await account.GetAccessToken());
        Assert.NotNull(_store.Text);
        _store.CannotClear = false;

        await account.SignOut();

        Assert.Null(account.Message);
        Assert.Null(_store.Text);
        Assert.Null(_server.RefreshToken);
    }

    [Fact]
    public async Task A_token_is_never_sent_to_another_server()
    {
        await SignedIn();
        _server.Requests.Clear();
        var other = new Account(new SignInServer(new Uri("https://other.test/"), _server), _store, _clock, _server.Browser);

        await other.Start();

        Assert.True(other.IsSignedOut);
        Assert.Empty(_server.Requests);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task A_saved_sign_in_that_cannot_be_read_is_no_sign_in(string text)
    {
        _store.Text = text;

        Assert.True((await Restarted()).IsSignedOut);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task No_text_the_app_shows_or_logs_holds_a_token()
    {
        var texts = new List<string?>();
        var account = await SignedIn();
        account.PropertyChanged += (_, _) => texts.AddRange([account.Message, account.Progress, account.StoreNote, account.MenuName]);
        foreach (var answer in new[] { "{", "[]", $$"""{"access_token":"{{_server.RefreshToken}}"}""" })
        {
            AccessTokenRunsOut();
            _server.Answers["/connect/token"] = (HttpStatusCode.OK, answer);
            await account.GetAccessToken();
        }

        _server.Answers["/connect/token"] = (HttpStatusCode.OK, $$"""{"access_token":"{{_server.Secrets[^1]}}","id_token":5}""");
        var error = await Assert.ThrowsAsync<SignInException>(() => new SignInServer(FakeServer.Address, _server).Refresh(_server.RefreshToken!));
        texts.Add(error.ToString());
        texts.Add(new Tokens("access", TimeSpan.Zero, "refresh", "1", null).ToString());

        Assert.DoesNotContain(texts, t => t is not null && _server.Secrets.Any(t.Contains));
        Assert.Equal("Tokens", texts[^1]);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("https://roma.example.com", "https://roma.example.com/")]
    [InlineData(" https://roma.example.com/ ", "https://roma.example.com/")]
    [InlineData("https://example.com/roma", "https://example.com/roma/")]
    public void The_server_address_can_be_empty_or_https(string? text, string? expected) =>
        Assert.Equal(expected, SignInServer.ParseAddress(text)?.AbsoluteUri);

    [Theory]
    [InlineData("http://roma.example.com")]
    [InlineData("roma.example.com")]
    [InlineData("https://")]
    [InlineData("https://user@roma.example.com")]
    [InlineData("https://roma.example.com/?a=b")]
    public void Any_other_server_address_is_refused(string text) =>
        Assert.Throws<InvalidOperationException>(() => SignInServer.ParseAddress(text));

    [Fact]
    public void The_address_this_build_was_made_with_can_be_used()
    {
        var setting = typeof(SignInServer).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RomaServerAddress").Value;

        Assert.Equal(string.IsNullOrEmpty(setting), SignInServer.BuiltInAddress is null);
    }
}
