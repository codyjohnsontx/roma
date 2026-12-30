using System.ComponentModel;
using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Roma.App.Days;
using Roma.App.SignIn;
using Roma.App.Sync;
using Roma.Core.Days;
using Roma.Core.Sync;
using Xunit;

namespace Roma.App.Tests;

/// <summary>
/// The message that this computer's clock is far behind. The server stamps each answer with its own time, in the Date
/// header, and the app compares that with its own clock when the answer has come. A clock that is ahead is not a matter
/// for this message: the server refuses its changes, and the app says so in other words.
/// </summary>
public sealed class ClockBehindTests : ScreenTest
{
    private const string Message =
        "This computer's clock is behind, so a change made here can be replaced by an older one from another of your computers. "
        + "Correct the date and time in the system settings.";

    private const string AheadMessage =
        "This computer's clock is ahead, so your changes cannot be synced. Correct the date and time in the system settings, and Roma sends them.";

    private const string SignedInMenu = "Account, signed in as " + FakeServer.Person;

    private readonly FakeServer _server = new();
    private readonly FakeTokenStore _store = new();
    private readonly List<string> _said = [];
    private Account? _account;

    /// <summary>What stands between the app and the server, when a test puts something there.</summary>
    private HttpMessageHandler? _wire;

    /// <summary>How far the computer's clock is behind the server's, which is right.</summary>
    private TimeSpan _behind;

    private Syncer Sync => _account!.Sync!;

    /// <summary>The time on the server's clock, as a server writes it in the Date header: in whole seconds.</summary>
    private string ServerTime() => (Clock.GetUtcNow() + _behind).ToString("R");

    /// <summary>Signed in and synced with a server that tells its time, on a computer whose clock is this far behind.</summary>
    private async Task<Screen> SignedIn(TimeSpan behind = default, double width = 600, double height = 720)
    {
        _behind = behind;
        _server.Date ??= ServerTime;
        MakeAccount = _ => _account = new Account(new SignInServer(FakeServer.Address, _wire ?? _server), _store, Clock, _server.Browser);
        Seed(list =>
        {
            var work = list.AddSection("Work").Id;
            list.AddOneOffItem(Dec22, work, "Call the bank");
            list.AddRoutineItem(Dec22, work, "Practice guitar", TimerSetup.Countdown(15));
        });
        var screen = Start(width, height);
        // Everything the app ever says about sync, also what comes and goes between two looks at the screen.
        Sync.PropertyChanged += Note;
        await _account!.SignIn();
        await Until(screen, () => Sync.Status == SyncStatus.Synced);
        return screen;
    }

    private void Note(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Syncer.Notice) && Sync.Notice is { } notice)
        {
            _said.Add(notice);
        }
    }

    private static async Task Until(Screen screen, Func<bool> done)
    {
        var limit = Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        screen.Settle();
        while (!done())
        {
            Assert.False(limit.IsCompleted, $"Waited too long. Visible: {string.Join(" | ", screen.Texts)}");
            await Task.Delay(5, TestContext.Current.CancellationToken);
            screen.Settle();
        }

        screen.Settle();
    }

    private async Task Syncs(Screen screen)
    {
        await Sync.SyncNow();
        screen.Settle();
    }

    /// <summary>The person sets the computer's clock right. The app is not told: it looks at the clock by itself.</summary>
    private void CorrectTheClock(Screen screen)
    {
        var wrongBy = _behind;
        _behind = TimeSpan.Zero;
        Pass(screen, wrongBy);
    }

    [AvaloniaFact]
    public async Task A_clock_far_behind_shows_a_message_below_the_list_and_sync_goes_on()
    {
        var screen = await SignedIn(behind: TimeSpan.FromHours(2));

        Assert.Contains(Message, screen.Texts);
        // The same box as for a clock that is ahead, in its place below the list, and read out by a screen reader when it appears.
        var text = screen.Shown<TextBlock>().Single(t => t.Text == Message);
        Assert.Equal("SyncProblem", text.Name);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(text));
        var notices = text.GetVisualAncestors().OfType<Border>().Single(b => b.Name == "Notices");
        var list = screen.Shown<DayListView>().Single().GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.True(Top(screen, notices) >= Top(screen, list) + list.Bounds.Height, "The message is not below the list.");
        Assert.False(Sync.IsNews);
        Assert.True(Sync.CanCloseNotice);
        Assert.False(screen.Has<Button>("Sign out and keep the lists apart"));

        // It only informs: the list is synced, the menu says so, and nothing is left to try again.
        Assert.Equal((SyncStatus.Synced, "Synced just now", null, false), (Sync.Status, Sync.StatusText, Sync.Detail, Sync.CanTryAgain));
        var pushes = _server.Requests.Count(r => r == "/sync/push");
        screen.Click<CheckBox>("Call the bank");
        Pass(screen, Syncer.ChangeDelay);
        await Until(screen, () => _server.Requests.Count(r => r == "/sync/push") > pushes && Sync.Status == SyncStatus.Synced);
        Assert.Equal(["[x] Call the bank", "[ ] Practice guitar (every day)"], SavedItems("Work"));
        Assert.Contains(Message, screen.Texts);

        static double Top(Screen screen, Visual control) => control.TranslatePoint(default, screen.Window)!.Value.Y;
    }

    [AvaloniaTheory]
    // Far behind is more than the 5 minutes that the server allows a clock to be ahead.
    [InlineData(301_000, true)]
    [InlineData(600_000, true)]
    [InlineData(400 * 86_400_000L, true)]
    [InlineData(300_000, false)]
    [InlineData(299_000, false)]
    [InlineData(1_000, false)]
    [InlineData(0, false)]
    // The header has whole seconds, cut off and never rounded up, so it never makes a clock look further behind than it is.
    [InlineData(300_999, false)]
    // A clock that is ahead of the server's, and an old time from something between the app and the server.
    [InlineData(-1_000, false)]
    [InlineData(-300_000, false)]
    [InlineData(-301_000, false)]
    [InlineData(-7_200_000, false)]
    [InlineData(-400 * 86_400_000L, false)]
    public async Task The_message_shows_only_for_a_clock_more_than_5_minutes_behind(long behindMilliseconds, bool isShown)
    {
        Assert.Equal(TimeSpan.FromMinutes(5), PushRequest.MaxClockLead);

        var screen = await SignedIn(behind: TimeSpan.FromMilliseconds(behindMilliseconds));
        await Syncs(screen);

        Assert.Equal(isShown ? Message : null, Sync.Notice);
        Assert.Equal(isShown, screen.Texts.Contains(Message));
        Assert.Equal(isShown ? [Message] : [], _said.Distinct());
        Assert.Equal(SyncStatus.Synced, Sync.Status);
    }

    [AvaloniaFact]
    public async Task The_part_of_a_second_on_the_computers_clock_makes_no_false_message()
    {
        // 5 minutes behind to the millisecond. The server cuts its time down to the second, the computer's clock is not cut.
        Clock.Advance(TimeSpan.FromMilliseconds(900));
        var screen = await SignedIn(behind: TimeSpan.FromMinutes(5));
        await Syncs(screen);

        Assert.Empty(_said);
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("0")]
    [InlineData("1798614410")]
    [InlineData("Wed, 30 Dec 2026 25:61:00 GMT")]
    [InlineData("Wed, 31 Feb 2027 10:00:00 GMT")]
    [InlineData("2027-01-01")]
    public async Task An_answer_with_no_time_or_an_odd_one_shows_nothing(string? date)
    {
        // The computer's clock is right or wrong: without the server's time nobody can tell.
        _server.Date = () => date;
        var screen = await SignedIn();
        await Syncs(screen);

        Assert.Empty(_said);
        Assert.Equal((SyncStatus.Synced, null), (Sync.Status, Sync.Notice));
    }

    [AvaloniaTheory]
    [InlineData("Wednesday, 23-Dec-26 05:00:00 GMT")]
    [InlineData("Wed Dec 23 05:00:00 2026")]
    [InlineData("Wed, 23 Dec 2026 05:00:00 +0000")]
    [InlineData("Wed, 23 Dec 2026 06:00:00 +0100")]
    public async Task The_older_ways_to_write_the_time_are_read_like_the_usual_one(string date)
    {
        // The computer's clock shows December 22, 9:00 AM in UTC-6, which is 15:00 UTC. The server says it is 14 hours later.
        var screen = await SignedIn();
        _server.Date = () => date;
        await Syncs(screen);

        Assert.Equal(Message, Sync.Notice);
    }

    /// <summary>
    /// One sync whose request for new rows gets its answer only after this long. Either the server is slow to answer, as when it
    /// wakes, and stamps its time when it does. Or it answers at once, and the answer is long on its way back, or the computer
    /// sleeps before it reads it: then the stamp is that much older when it comes.
    /// </summary>
    private async Task SyncsWithALateAnswer(Screen screen, TimeSpan late, bool isStampedFirst)
    {
        var requests = _server.Requests.Count;
        _server.HoldSync = new TaskCompletionSource();
        var sync = Sync.SyncNow();
        await Until(screen, () => _server.Requests.Count > requests);
        Assert.Equal("/sync/pull", _server.Requests[^1]);
        if (isStampedFirst)
        {
            var stamp = ServerTime();
            _server.Date = () => stamp;
        }

        Pass(screen, late);
        _server.HoldSync.SetResult();
        _server.HoldSync = null;
        // The app has seen the time pass, so it syncs once more right after this one. Both are over when this returns.
        await sync;
        _server.Date = ServerTime;
    }

    [AvaloniaTheory]
    [InlineData(6, true)]
    [InlineData(10, true)]
    [InlineData(8 * 60, true)]
    [InlineData(6, false)]
    [InlineData(10, false)]
    [InlineData(8 * 60, false)]
    public async Task A_late_answer_shows_nothing_on_a_right_clock(int minutes, bool isStampedFirst)
    {
        var screen = await SignedIn();

        await SyncsWithALateAnswer(screen, TimeSpan.FromMinutes(minutes), isStampedFirst);
        await Until(screen, () => Sync.Status == SyncStatus.Synced);

        Assert.Empty(_said);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_clock_that_is_behind_is_still_found_when_the_answer_was_not_late_enough_to_hide_it(bool isStampedFirst)
    {
        // 2 hours behind, and the answer takes 10 minutes: when it comes, the clock is still at least 1 hour and 50 minutes behind the stamp.
        var screen = await SignedIn();
        _behind = TimeSpan.FromHours(2);

        await SyncsWithALateAnswer(screen, TimeSpan.FromMinutes(10), isStampedFirst);
        await Until(screen, () => Sync.Status == SyncStatus.Synced);

        Assert.Contains(Message, screen.Texts);
    }

    [AvaloniaFact]
    public async Task The_message_goes_by_itself_after_the_next_sync_with_a_right_clock()
    {
        var screen = await SignedIn(behind: TimeSpan.FromHours(2));
        Assert.Contains(Message, screen.Texts);

        // While the clock stays wrong, the message stays, sync after sync.
        Pass(screen, Syncer.Interval);
        await Until(screen, () => Sync.Status == SyncStatus.Synced);
        Assert.Contains(Message, screen.Texts);

        // Nobody presses anything: the app sees within half a minute that the clock was set, and syncs.
        var requests = _server.Requests.Count;
        CorrectTheClock(screen);
        Pass(screen, Syncer.Beat);
        // The message goes with the answer that shows a right clock, a moment before that sync is done.
        await Until(screen, () => _server.Requests.Count > requests && !Sync.HasNotice);
        await Until(screen, () => Sync.Status == SyncStatus.Synced);

        Assert.DoesNotContain(Message, screen.Texts);
        Assert.Equal(SyncStatus.Synced, Sync.Status);
    }

    [AvaloniaFact]
    public async Task Without_an_answer_the_message_stays_as_it_is()
    {
        var screen = await SignedIn(behind: TimeSpan.FromHours(2));
        _server.Offline.Add("*");
        CorrectTheClock(screen);
        await Syncs(screen);

        // The clock is right now, and nothing has told the app.
        Assert.Equal(SyncStatus.Offline, Sync.Status);
        Assert.Contains(Message, screen.Texts);

        _server.Offline.Clear();
        await Syncs(screen);
        Assert.DoesNotContain(Message, screen.Texts);

        // And the other way round: offline, a clock that goes wrong is not known to be wrong.
        _server.Offline.Add("*");
        _behind = TimeSpan.FromHours(2);
        await Syncs(screen);
        Assert.Null(Sync.Notice);
    }

    [AvaloniaFact]
    public async Task The_message_goes_when_an_answer_no_longer_tells_the_time()
    {
        var screen = await SignedIn(behind: TimeSpan.FromHours(2));
        Assert.Contains(Message, screen.Texts);

        _server.Date = null;
        await Syncs(screen);

        Assert.Null(Sync.Notice);
        Assert.DoesNotContain(Message, screen.Texts);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_message_closes_and_comes_back_only_after_the_clock_was_right_in_between(bool withKeyboard)
    {
        var screen = await SignedIn(behind: TimeSpan.FromHours(2));
        var close = screen.Find<Button>("Close the sync message");
        if (withKeyboard)
        {
            close.Focus(NavigationMethod.Tab);
            screen.Press(PhysicalKey.Enter);
            Assert.Equal(SignedInMenu, screen.FocusedName);
        }
        else
        {
            screen.Click(close);
        }

        Assert.False(Sync.HasNotice);
        Assert.DoesNotContain(Message, screen.Texts);

        // Still behind at the next syncs: the person has read it, so it stays closed.
        await Syncs(screen);
        Pass(screen, Syncer.Interval);
        await Until(screen, () => Sync.Status == SyncStatus.Synced);
        Assert.False(Sync.HasNotice);

        CorrectTheClock(screen);
        await Syncs(screen);
        Assert.False(Sync.HasNotice);

        _behind = TimeSpan.FromMinutes(10);
        await Syncs(screen);
        Assert.Contains(Message, screen.Texts);
    }

    [AvaloniaFact]
    public async Task Signing_out_takes_the_message_away_and_the_next_sign_in_finds_it_again()
    {
        var screen = await SignedIn(behind: TimeSpan.FromHours(2));
        await _account!.SignOut();
        screen.Settle();
        Assert.Null(Sync.Notice);
        Assert.DoesNotContain(Message, screen.Texts);

        await _account.SignIn();
        await Until(screen, () => Sync.Status == SyncStatus.Synced);
        Assert.Contains(Message, screen.Texts);
    }

    [AvaloniaFact]
    public async Task A_sign_out_in_the_instant_after_an_answer_came_leaves_no_message()
    {
        var door = new Doorstep(_server);
        _wire = door;
        var screen = await SignedIn();
        _behind = TimeSpan.FromHours(2);
        door.Hold = new TaskCompletionSource();
        var sync = Sync.SyncNow();
        await Until(screen, () => door.Held > 0);

        // The person signs out. The keyring has let go of the sign-in, and the rest of the sign-out waits for the screen's thread.
        var signOut = _account!.SignOut();
        Assert.True(SpinWait.SpinUntil(() => _store.Text is null, TimeSpan.FromSeconds(10)));
        Thread.Sleep(100);
        // Only then is the answer all there, so the app looks at it after the sign-out.
        door.Hold.SetResult();
        Thread.Sleep(100);
        await signOut;
        await sync;
        screen.Settle();

        Assert.False(_account.IsSignedIn);
        Assert.Null(Sync.Notice);
        Assert.DoesNotContain(Message, screen.Texts);
        Assert.Empty(_said);
    }

    /// <summary>
    /// Holds an answer to a request for new rows at the last step before the app looks at it: the server has answered,
    /// with its time on the answer, and nothing can take the answer back.
    /// </summary>
    private sealed class Doorstep(HttpMessageHandler server) : DelegatingHandler(server)
    {
        private int _held;

        public TaskCompletionSource? Hold { get; set; }

        /// <summary>How many answers have waited here.</summary>
        public int Held => _held;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var reply = await base.SendAsync(request, cancel);
            if (request.RequestUri!.AbsolutePath == "/sync/pull" && Hold is { } hold)
            {
                Interlocked.Increment(ref _held);
                // Not back on the screen's thread: the answer is ready whatever that thread does meanwhile.
                await hold.Task.ConfigureAwait(false);
            }

            return reply;
        }
    }

    [AvaloniaFact]
    public async Task Trouble_that_stops_sync_is_said_first_and_the_clock_after_it()
    {
        // Changes stamped while the clock was ahead wait here, and the clock is behind by now.
        var screen = await SignedIn(behind: TimeSpan.FromHours(2));
        screen.Click<CheckBox>("Call the bank");
        _server.Answers["/sync/push"] = (HttpStatusCode.Conflict, """{"error":"clock_ahead","message":"Refused by the test."}""");
        await Syncs(screen);
        Assert.Equal((SyncStatus.WrongClock, AheadMessage), (Sync.Status, Sync.Notice));

        screen.Click("Close the sync message");
        Assert.Equal(Message, Sync.Notice);

        _server.Answers.Clear();
        await Sync.TryAgain();
        screen.Settle();
        Assert.Equal((SyncStatus.Synced, Message), (Sync.Status, Sync.Notice));
    }

    [AvaloniaFact]
    public async Task The_news_of_a_stopped_timer_waits_behind_the_clock_message()
    {
        var screen = await SignedIn(behind: TimeSpan.FromHours(2));
        screen.Click("Timer for Practice guitar");
        screen.Click("Start the timer for Practice guitar");
        _server.Answers["/sync/push"] = (HttpStatusCode.Conflict, """{"error":"timer_running","message":"Refused by the test."}""");
        await Syncs(screen);
        Assert.Null(screen.TimerBar);
        Assert.Equal(Message, Sync.Notice);

        screen.Click("Close the sync message");
        Assert.StartsWith("Your timer was stopped", Sync.Notice);
        Assert.True(Sync.IsNews);
        screen.Click("Close the sync message");
        Assert.Null(Sync.Notice);
    }

    [AvaloniaTheory]
    [InlineData("Light", 360, 400)]
    [InlineData("Dark", 360, 400)]
    [InlineData("Light", 600, 720)]
    [InlineData("Dark", 600, 720)]
    [InlineData("Light", 1100, 800)]
    [InlineData("Dark", 1100, 800)]
    public async Task Pictures(string theme, int width, int height)
    {
        var screen = await SignedIn(TimeSpan.FromHours(2), width, height);
        screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        Draw("behind");

        screen.Click("Timer for Practice guitar");
        screen.Click("Start the timer for Practice guitar");
        Draw("behind-and-timer");

        // The message fits across the window, with its button, at every size.
        var text = screen.Shown<TextBlock>().Single(t => t.Text == Message);
        var close = screen.Find<Button>("Close the sync message");
        foreach (var part in new Control[] { text, close })
        {
            var left = part.TranslatePoint(default, screen.Window)!.Value.X;
            Assert.True(left >= 0 && left + part.Bounds.Width <= width, $"{part.Name} goes from {left} to {left + part.Bounds.Width} in a window of {width}.");
        }

        void Draw(string state)
        {
            var frame = Screenshots.Capture(screen, $"clock-{state}-{theme.ToLowerInvariant()}-{width}x{height}");
            Assert.Equal(width, frame.PixelSize.Width);
            Assert.Equal(theme == "Dark" ? 0x1C1917 : 0xFAF7F5, Screenshots.ColourAt(frame, 3, 3));
        }
    }
}
