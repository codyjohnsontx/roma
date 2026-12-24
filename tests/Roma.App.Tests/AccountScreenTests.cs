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

/// <summary>The account menu and the sign-in notice, with the mouse, with the keyboard alone and as pictures.</summary>
public sealed class AccountScreenTests : ScreenTest
{
    private const string SignInButton = "Sign in with Google";
    private const string SignedInMenu = "Account, signed in as " + FakeServer.Person;
    private const string SignedOutMenu = "Account, not signed in";

    private readonly FakeServer _server = new();
    private readonly FakeTokenStore _store = new();
    private Func<Uri, Task<bool>> _browser;
    private Account? _account;
    private Uri? _page;

    public AccountScreenTests()
    {
        _browser = _server.Browser;
        MakeAccount = _ => _account = new Account(new SignInServer(FakeServer.Address, _server), _store, Clock, page =>
        {
            _page = page;
            return _browser(page);
        });
    }

    private static async Task Until(Screen screen, Func<bool> done)
    {
        var limit = Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        screen.Settle();
        while (!done())
        {
            Assert.False(limit.IsCompleted, $"Waited too long. Focus: {screen.FocusedName}. Visible: {string.Join(" | ", screen.Texts)}");
            await Task.Delay(5, TestContext.Current.CancellationToken);
            screen.Settle();
        }
    }

    /// <summary>Signs in with the mouse from a fresh start.</summary>
    private async Task<Screen> SignedIn(int width = 600, int height = 720)
    {
        var screen = Start(width, height);
        screen.Click(SignedOutMenu);
        screen.Click(SignInButton);
        await Until(screen, () => _account!.IsSignedIn);
        return screen;
    }

    private void BrowserNeverComesBack() => _browser = _ => Task.FromResult(true);

    [AvaloniaFact]
    public void A_build_without_a_server_address_shows_no_account_control()
    {
        MakeAccount = null;

        var screen = Start();

        Assert.DoesNotContain(screen.Shown<Control>(), c => c is AccountMenu or AccountNotice);
        Assert.DoesNotContain(screen.Shown<Button>(), b => Screen.SpokenName(b).Contains("ccount", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Signing_in_and_out_with_the_mouse()
    {
        var screen = await SignedIn();

        screen.Click(SignedInMenu);
        Assert.False(screen.HasFocusOutline);
        Assert.Contains(FakeServer.Person, screen.Texts);
        Assert.False(screen.Has<Button>(SignInButton));

        screen.Click("Sign out");
        await Until(screen, () => _server.RefreshToken is null);

        Assert.True(screen.Has<Button>(SignedOutMenu));
        Assert.False(screen.Has<Button>("Sign out"));
        Assert.Null(_store.Text);
    }

    [AvaloniaFact]
    public async Task Signing_in_and_out_with_the_keyboard_alone()
    {
        BrowserNeverComesBack();
        var screen = Start();

        // The account button comes after Past days, before the list.
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal(SignedOutMenu, screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal(SignInButton, screen.FocusedName);
        Assert.True(screen.HasFocusOutline);
        screen.Press(PhysicalKey.Escape);
        Assert.False(screen.Has<Button>(SignInButton));
        Assert.Equal(SignedOutMenu, screen.FocusedName);

        // Cancelling goes back to where it started.
        screen.Press(PhysicalKey.Space);
        screen.Press(PhysicalKey.Enter);
        await Until(screen, () => _page is not null);
        Assert.Equal("Cancel signing in", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        await Until(screen, () => _account!.IsSignedOut);
        Assert.Equal(SignedOutMenu, screen.FocusedName);

        _browser = _server.Browser;
        screen.Press(PhysicalKey.Enter);
        screen.Press(PhysicalKey.Enter);
        await Until(screen, () => _account!.IsSignedIn);
        Assert.Equal(SignedInMenu, screen.FocusedName);

        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Sign out", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        await Until(screen, () => _server.RefreshToken is null);
        Assert.Equal(SignedOutMenu, screen.FocusedName);
    }

    [AvaloniaFact]
    public async Task A_sign_in_that_failed_can_be_tried_again_or_closed()
    {
        _browser = _ => Task.FromResult(false);
        var screen = Start();
        screen.Click(SignedOutMenu);
        screen.Click(SignInButton);
        await Until(screen, () => _account!.HasNotice && _account.IsSignedOut);

        Assert.Contains("Roma could not open your browser.", screen.Texts);
        Assert.Equal(SignInButton, screen.FocusedName);
        screen.Click("Close the sign-in message");
        Assert.DoesNotContain("Roma could not open your browser.", screen.Texts);
        Assert.Equal(SignedOutMenu, screen.FocusedName);
    }

    [AvaloniaFact]
    public async Task While_signing_in_the_list_can_be_used()
    {
        BrowserNeverComesBack();
        var screen = Start();
        screen.Click(SignedOutMenu);
        screen.Click(SignInButton);
        await Until(screen, () => _page is not null);
        Assert.Contains("Your browser is open. Finish signing in there.", screen.Texts);

        screen.Type("New section name", "Work");
        screen.Press(PhysicalKey.Enter);

        Assert.Equal(["Work 0/0"], screen.Sections);
        Assert.True(_account!.IsSigningIn);
        screen.Click("Cancel signing in");
        await Until(screen, () => _account.IsSignedOut);
    }

    [AvaloniaFact]
    public async Task Offline_the_list_shows_no_error_and_the_menu_says_why()
    {
        await SignedIn();
        _server.Offline.Add("*");
        var screen = Start();
        await Until(screen, () => _account!.Sync!.Status == SyncStatus.Offline);

        Assert.DoesNotContain(screen.Texts, t => t.Contains("could not reach", StringComparison.Ordinal));
        screen.Click(SignedInMenu);
        Assert.Contains("Roma could not reach the server. Your list still works on this computer.", screen.Texts);

        _server.Offline.Clear();
        screen.Find<Button>("Try again").Focus(NavigationMethod.Tab);
        screen.Press(PhysicalKey.Enter);
        await Until(screen, () => _account!.Sync!.Status == SyncStatus.Synced);
        Assert.False(screen.Has<Button>("Try again"));
        Assert.Equal("Sign out", screen.FocusedName);
    }

    [AvaloniaFact]
    public async Task A_sign_out_that_failed_is_tried_again_with_sign_out()
    {
        var screen = await SignedIn();
        _store.CannotClear = true;
        _server.Offline.Add("/connect/revoke");
        await Until(screen, () => _account!.Sync!.Status == SyncStatus.Synced);
        screen.Click(SignedInMenu);
        screen.Click("Sign out");
        await Until(screen, () => _account!.Message is not null);

        Assert.Contains(screen.Texts, t => t.Contains("Press Sign out", StringComparison.Ordinal));
        Assert.False(screen.Has<Button>("Try again"));

        // Opened with the keyboard, the menu starts at the button that is there.
        screen.Press(PhysicalKey.Escape);
        screen.Find<Button>(SignedInMenu).Focus(NavigationMethod.Tab);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Sign out", screen.FocusedName);

        _store.CannotClear = false;
        _server.Offline.Clear();
        screen.Press(PhysicalKey.Enter);
        await Until(screen, () => _account!.IsSignedOut);
        Assert.Null(_store.Text);
    }

    [AvaloniaFact]
    public async Task A_sign_in_the_server_ended_asks_for_a_new_one_in_the_list_without_taking_the_focus()
    {
        await SignedIn();
        _server.Answers["/connect/token"] = (HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
        var screen = Start();
        await Until(screen, () => _account!.HasNotice);

        Assert.Contains(screen.Texts, t => t.StartsWith("Your sign-in has ended.", StringComparison.Ordinal));
        Assert.True(screen.Has<Button>(SignInButton));
        Assert.Null(screen.FocusedName);
    }

    [AvaloniaTheory]
    [InlineData(600, 720)]
    [InlineData(360, 400)]
    public async Task Everything_fits_in_the_window_and_has_its_own_name(int width, int height)
    {
        _server.Email = "a.person.with.a.rather.long.address@mail.department.example.com";
        await SignedIn(width, height);
        _server.Offline.Add("*");
        _store.CannotWrite = true;
        var screen = Start(width, height);
        await Until(screen, () => _account!.Message is not null);
        screen.Click(_account!.MenuName);
        AssertFits(screen);

        screen.Press(PhysicalKey.Escape);
        await _account.SignOut();
        screen.Settle();
        Assert.True(_account.HasNotice);
        AssertFits(screen);
    }

    [AvaloniaTheory]
    [InlineData(600, 720)]
    [InlineData(360, 400)]
    public async Task The_menu_the_past_days_and_a_running_timer_work_together_with_the_keyboard_alone(int width, int height)
    {
        var screen = await SignedInWithATimer(width, height);
        screen.Press(PhysicalKey.Tab);
        while (screen.FocusedName != "Past days")
        {
            screen.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        }

        // The timer goes on counting while the menu is open, and the menu stays open.
        screen.Press(PhysicalKey.Tab);
        Assert.Equal(SignedInMenu, screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal("Sign out", screen.FocusedName);
        Assert.True(screen.HasFocusOutline);
        Pass(screen, TimeSpan.FromMinutes(1));
        Assert.Equal("Inbox to zero | Countdown | 14:00", screen.TimerBar);
        Assert.Equal("Sign out", screen.FocusedName);
        AssertFits(screen);
        Screenshots.Capture(screen, $"account-with-timer-{width}x{height}");

        // The past days have no account button. The bar stays, and closing them goes back to the header.
        screen.Press(PhysicalKey.Escape);
        Assert.Equal(SignedInMenu, screen.FocusedName);
        screen.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        screen.Press(PhysicalKey.Enter);
        Assert.False(screen.Has<Button>(SignedInMenu));
        Assert.Equal("Inbox to zero | Countdown | 14:00", screen.TimerBar);
        AssertFits(screen);
        screen.Press(PhysicalKey.Escape);
        Assert.Equal("Past days", screen.FocusedName);

        // A timer that finishes under the open menu takes its bar away and leaves the menu and the focus alone.
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Enter);
        Pass(screen, TimeSpan.FromMinutes(14));
        Assert.Null(screen.TimerBar);
        Assert.Equal("Sign out", screen.FocusedName);
        screen.Press(PhysicalKey.Enter);
        await Until(screen, () => _account!.IsSignedOut);
        Assert.Equal(SignedOutMenu, screen.FocusedName);
        Assert.Equal(["[x] Inbox to zero | every day | 15 min"], screen.Items("Work"));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_sign_in_that_ends_while_a_timer_runs_leaves_the_timer_running(bool onPastDays)
    {
        var screen = await SignedInWithATimer(360, 400);
        // The next sync finds out.
        _server.Answers["/sync/pull"] = (HttpStatusCode.Unauthorized, "");
        _server.Answers["/connect/token"] = (HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
        screen.Click(onPastDays ? "Past days" : SignedInMenu);
        if (onPastDays)
        {
            screen.Find<Button>("Pause the timer").Focus(NavigationMethod.Tab);
        }

        Pass(screen, TimeSpan.FromMinutes(1));
        await _account!.Sync!.SyncNow();
        screen.Settle();

        // The open menu closes and gives the focus back to its button. In the timer bar the focus stays where it was.
        Assert.True(_account.HasNotice);
        Assert.False(screen.Has<Button>("Sign out"));
        Assert.Equal("Inbox to zero | Countdown | 14:00", screen.TimerBar);
        Assert.Equal(onPastDays ? "Pause the timer" : SignedOutMenu, screen.FocusedName);
        if (onPastDays)
        {
            // The message waits in today's list.
            Assert.DoesNotContain(screen.Texts, t => t.StartsWith("Your sign-in has ended.", StringComparison.Ordinal));
            screen.Click("Back to today");
        }

        Assert.Contains(screen.Texts, t => t.StartsWith("Your sign-in has ended.", StringComparison.Ordinal));
        AssertFits(screen);
        screen.Click("Stop the timer");
        Assert.Null(screen.TimerBar);
        Assert.Equal(["Inbox to zero: 60"], SavedTime());
    }

    /// <summary>Signed in for an hour, with a 15 minute timer just started.</summary>
    private async Task<Screen> SignedInWithATimer(int width, int height)
    {
        Seed(list => list.AddRoutineItem(Dec22, list.AddSection("Work").Id, "Inbox to zero", TimerSetup.Countdown(15)));
        var screen = await SignedIn(width, height);
        Pass(screen, TimeSpan.FromHours(1));
        // The hour starts a sync. It must not still run when a test changes what the server answers.
        await Until(screen, () => _account!.Sync!.Status == SyncStatus.Synced);
        screen.Click("Timer for Inbox to zero");
        screen.Click("Start the timer for Inbox to zero");
        Assert.Equal("Inbox to zero | Countdown | 15:00", screen.TimerBar);
        return screen;
    }

    [AvaloniaTheory]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    public async Task Pictures(string theme, int width, int height)
    {
        Seed(list =>
        {
            var work = list.AddSection("Work").Id;
            list.AddRoutineItem(Dec22, work, "Inbox to zero", TimerSetup.Countdown(15));
            list.AddOneOffItem(Dec22, work, "Reply to Sam");
        });
        BrowserNeverComesBack();
        var screen = Start(width, height);
        Draw("closed");
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Tab);
        screen.Press(PhysicalKey.Enter);
        Draw("signed-out");
        screen.Press(PhysicalKey.Enter);
        await Until(screen, () => _page is not null);
        Draw("signing-in");
        screen.Press(PhysicalKey.Enter);
        await Until(screen, () => _account!.IsSignedOut);

        _browser = _server.Browser;
        await _account!.SignIn();
        screen.Press(PhysicalKey.Enter);
        Draw("signed-in");
        screen.Press(PhysicalKey.Escape);

        _server.Offline.Add("*");
        screen = Start(width, height);
        await Until(screen, () => _account!.Sync!.Status == SyncStatus.Offline);
        screen.Click(SignedInMenu);
        Draw("offline");

        _server.Offline.Clear();
        _server.Answers["/connect/token"] = (HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
        screen.Click("Try again");
        await Until(screen, () => _account!.HasNotice);
        Draw("ended");

        _store.CannotRead = _store.CannotWrite = true;
        screen = Start(width, height);
        await Until(screen, () => _account!.StoreNote is not null);
        screen.Click(SignedOutMenu);
        Draw("no-keyring");

        void Draw(string state)
        {
            screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
            var frame = Screenshots.Capture(screen, $"account-{state}-{theme.ToLowerInvariant()}-{width}x{height}");
            Assert.Equal(width, frame.PixelSize.Width);
            Assert.Equal(theme == "Dark" ? 0x1C1917 : 0xFAF7F5, Screenshots.ColourAt(frame, 3, 3));
        }
    }

    private static void AssertFits(Screen screen)
    {
        var size = screen.Window.ClientSize;
        var ours = screen.Shown<Control>().Where(c => c is Button or TextBlock).ToList();
        foreach (var control in ours)
        {
            var corner = control.TranslatePoint(default, screen.Window)!.Value;
            Assert.True(corner.X >= 0 && corner.X + control.Bounds.Width <= size.Width, $"\"{Screen.SpokenName(control)}\" spans {corner.X} to {corner.X + control.Bounds.Width}.");
        }

        var names = ours.OfType<Button>().Select(Screen.SpokenName).ToList();
        Assert.DoesNotContain(names, string.IsNullOrWhiteSpace);
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(screen.Shown<TextBlock>().Where(t => t.Name is "Message" or "Problem" or "Waiting"),
            t => Assert.Equal("Polite", AutomationProperties.GetLiveSetting(t).ToString()));
    }
}
