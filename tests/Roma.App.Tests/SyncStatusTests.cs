using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Roma.App.SignIn;
using Roma.App.Sync;
using Roma.Core.Days;
using Xunit;

namespace Roma.App.Tests;

/// <summary>The status line in the account menu and the box about sync, and that there is neither without a sign-in.</summary>
public sealed class SyncStatusTests : ScreenTest
{
    private const string SignedInMenu = "Account, signed in as " + FakeServer.Person;

    private readonly FakeServer _server = new();
    private readonly FakeTokenStore _store = new();
    private Account? _account;

    private Syncer Sync => _account!.Sync!;

    private void WithServer() => MakeAccount = _ => _account = new Account(new SignInServer(FakeServer.Address, _server), _store, Clock, _server.Browser);

    private async Task<Screen> SignedIn(double width = 600, double height = 720)
    {
        WithServer();
        Seed(list =>
        {
            var work = list.AddSection("Work").Id;
            list.AddOneOffItem(Dec22, work, "Call the bank");
            list.AddRoutineItem(Dec22, work, "Practice guitar");
        });
        var screen = Start(width, height);
        await _account!.SignIn();
        await Until(screen, SyncStatus.Synced);
        return screen;
    }

    private Task Until(Screen screen, SyncStatus status) => Until(screen, () => Sync.Status == status, status.ToString());

    private async Task Until(Screen screen, Func<bool> isDone, string what)
    {
        var limit = Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        screen.Settle();
        while (!isDone())
        {
            Assert.False(limit.IsCompleted, $"Waited too long for {what}. It is {Sync.Status}.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
            screen.Settle();
        }

        screen.Settle();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_a_sign_in_there_is_no_request_no_status_and_no_timer(bool hasServer)
    {
        if (hasServer)
        {
            WithServer();
        }

        var screen = Start();
        screen.Type("New section name", "Work");
        screen.Click("Add section");
        Pass(screen, TimeSpan.FromHours(1));

        Assert.Empty(_server.Requests);
        Assert.DoesNotContain(screen.Texts, t => t.Contains("sync", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["Work"], SavedSections());
        if (hasServer)
        {
            Assert.Equal((SyncStatus.Off, "", null), (Sync.Status, Sync.StatusText, Sync.Notice));
        }
    }

    [AvaloniaFact]
    public async Task Signing_out_ends_sync()
    {
        var screen = await SignedIn();
        await _account!.SignOut();
        var requests = _server.Requests.Count;

        screen.Click<CheckBox>("Practice guitar");
        Pass(screen, TimeSpan.FromHours(1));

        Assert.Equal(requests, _server.Requests.Count);
        Assert.Equal(SyncStatus.Off, Sync.Status);
    }

    [AvaloniaFact]
    public async Task The_status_line_tells_how_long_ago_the_last_sync_was()
    {
        var screen = await SignedIn();
        Assert.Equal("Synced just now", Sync.StatusText);
        _server.Offline.Add("*");
        Pass(screen, TimeSpan.FromMinutes(5));
        await Until(screen, SyncStatus.Offline);

        Assert.Equal("Your changes are kept on this computer and sent later. Last synced 5 min ago.", Sync.Detail);
        Assert.False(Sync.HasNotice);
        foreach (var (hours, text) in new[] { (1, "1 hour ago"), (4, "5 hours ago"), (20, "1 day ago"), (48, "3 days ago") })
        {
            Pass(screen, TimeSpan.FromHours(hours));
            await Until(screen, SyncStatus.Offline);
            Assert.EndsWith($"Last synced {text}.", Sync.Detail);
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Started_offline_the_status_tells_the_last_sync_of_the_signed_in_account_only(bool isOwnList)
    {
        await SignedIn();
        Quit();
        if (!isOwnList)
        {
            Sql("UPDATE SyncAccount SET AccountId = '2', Email = 'ben@example.com'");
        }

        Clock.Advance(TimeSpan.FromMinutes(5));
        _server.Offline.Add("*");
        var screen = Start();
        await Until(screen, SyncStatus.Offline);

        var detail = Sync.Detail!;
        Assert.Equal(isOwnList, detail.EndsWith(" Last synced 5 min ago.", StringComparison.Ordinal));
        Assert.Equal(isOwnList, detail.Contains("Last synced", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Started_offline_the_server_is_asked_once_until_the_next_try_is_due()
    {
        await SignedIn();
        Quit();
        _server.Offline.Add("*");
        var requests = _server.Requests.Count;

        var screen = Start();
        await Until(screen, SyncStatus.Offline);

        Assert.Equal(["/health"], _server.Requests.Skip(requests));
        Pass(screen, TimeSpan.FromSeconds(15));
        await Until(screen, SyncStatus.Offline);
        Assert.Equal(["/health", "/health"], _server.Requests.Skip(requests));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_sign_in_cancelled_while_the_keyring_saves_it_never_signs_in_and_sends_nothing(bool cannotClear)
    {
        WithServer();
        Seed(list => list.AddSection("Work"));
        var screen = Start();
        var hasSignedIn = false;
        _account!.PropertyChanged += (_, _) => hasSignedIn |= _account.IsSignedIn;
        var hold = _store.HoldWrite = new ManualResetEventSlim();
        var signingIn = _account.SignIn();
        await Task.Run(() => Assert.True(_store.IsWriting.Wait(TimeSpan.FromSeconds(10))), TestContext.Current.CancellationToken);

        _account.CancelSignIn();
        _store.CannotClear = cannotClear;
        if (cannotClear)
        {
            _server.Offline.Add("/connect/revoke");
        }

        hold.Set();
        await signingIn;
        screen.Settle();

        Assert.False(hasSignedIn);
        Assert.True(_account.IsSignedOut);
        Assert.DoesNotContain(_server.Requests, r => r.StartsWith("/sync", StringComparison.Ordinal));
        if (cannotClear)
        {
            // The sign-in is still there, so the person has to know.
            Assert.Contains("the next start will use it", _account.Message);
        }
        else
        {
            Assert.Null(_account.Message);
            Assert.Null(_store.Text);
            Assert.Null(_server.RefreshToken);
        }
    }

    [AvaloniaFact]
    public async Task A_message_can_be_closed_with_the_keyboard_and_comes_back_only_for_new_trouble()
    {
        var screen = await SignedIn();
        Refuse("not_allowed", HttpStatusCode.Forbidden);
        await Sync.SyncNow();
        screen.Settle();
        Assert.Contains(Sync.Notice, screen.Texts);

        screen.Find<Button>("Close the sync message").Focus(NavigationMethod.Tab);
        screen.Press(PhysicalKey.Enter);
        Assert.False(Sync.HasNotice);
        Assert.Equal(SignedInMenu, screen.FocusedName);
        await Sync.SyncNow();
        Assert.False(Sync.HasNotice);
        Assert.Equal("Not syncing", Sync.StatusText);

        Refuse("invalid_value", HttpStatusCode.BadRequest);
        await Sync.SyncNow();
        Assert.True(Sync.HasNotice);
        _server.Answers.Clear();
        await Sync.TryAgain();
        Assert.False(Sync.HasNotice);
    }

    [AvaloniaTheory]
    [InlineData(600, 720)]
    [InlineData(400, 420)]
    public async Task Pictures(int width, int height)
    {
        var screen = await SignedIn(width, height);
        InBothThemes("synced", menu: true);

        _server.Answers["/sync/pull"] = (HttpStatusCode.ServiceUnavailable, "");
        await Sync.SyncNow();
        InBothThemes("server-trouble", menu: true);
        _server.Answers.Clear();

        _server.HoldSync = new TaskCompletionSource();
        var requests = _server.Requests.Count;
        var syncing = Sync.SyncNow();
        // The wait for an answer is timed from just before the request, so the clock may move only once the server has it.
        await Until(screen, () => _server.Requests.Count > requests, "the held request");
        Pass(screen, Syncer.WakingAfter);
        await Until(screen, SyncStatus.WakingServer);
        InBothThemes("waking", menu: true);
        _server.HoldSync.SetResult();
        await syncing;

        _server.Offline.Add("*");
        await Sync.SyncNow();
        InBothThemes("offline", menu: true);
        _server.Offline.Clear();

        Refuse("clock_ahead", HttpStatusCode.Conflict);
        screen.Click<CheckBox>("Call the bank");
        await Sync.SyncNow();
        InBothThemes("clock", menu: false);
        _server.Answers.Clear();
        await Sync.TryAgain();

        screen.Click("Timer for Practice guitar");
        screen.Click("Start the timer for Practice guitar");
        Refuse("timer_running", HttpStatusCode.Conflict);
        await Sync.SyncNow();
        _server.Answers.Clear();
        await Sync.SyncNow();
        Assert.True(Sync.IsNews);
        Assert.Null(screen.TimerBar);
        InBothThemes("timer-stopped", menu: false);
        Sync.CloseNotice();

        Sql("UPDATE SyncAccount SET AccountId = '2', Email = 'ben@example.com'");
        await Sync.SyncNow();
        Assert.Equal(SyncStatus.OtherAccount, Sync.Status);
        InBothThemes("other-account", menu: false);

        void InBothThemes(string name, bool menu)
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current!.RequestedThemeVariant = theme;
                try
                {
                    screen.Settle();
                    if (menu)
                    {
                        screen.Click(SignedInMenu);
                    }

                    var text = menu ? Sync.StatusText : Sync.Notice!;
                    var block = screen.Shown<TextBlock>().Single(t => t.Text == text);
                    Screenshots.AssertDrawn(screen, block, $"sync-{name}-{width}x{height}-{theme}".ToLowerInvariant());
                    if (menu)
                    {
                        screen.Press(PhysicalKey.Escape);
                    }
                }
                finally
                {
                    Application.Current.RequestedThemeVariant = ThemeVariant.Default;
                }
            }
        }
    }

    /// <summary>The server refuses every sync request.</summary>
    private void Refuse(string error, HttpStatusCode status)
    {
        foreach (var path in new[] { "/sync/push", "/sync/pull" })
        {
            if (path == "/sync/push" || error is not ("clock_ahead" or "timer_running"))
            {
                _server.Answers[path] = (status, $$"""{"error":"{{error}}","message":"Refused by the test."}""");
            }
        }
    }
}
