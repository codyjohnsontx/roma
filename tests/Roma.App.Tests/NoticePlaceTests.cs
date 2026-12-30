using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Roma.App.Days;
using Roma.App.SignIn;
using Roma.App.Sync;
using Roma.App.Timers;
using Roma.Core.Days;
using Xunit;

namespace Roma.App.Tests;

/// <summary>
/// The messages about the sign-in and about sync come and go by themselves, so they must not move anything
/// a person may be about to click: a row keeps its place while a message appears, while it is there and after it goes.
/// The one exception is a list that was scrolled to its end while a message shows, or that needs scrolling only because of the message:
/// its last rows move down when the message goes.
/// They are below the list and above the timer bar, and cover neither.
/// </summary>
public sealed class NoticePlaceTests : ScreenTest
{
    private const string ClockMessage =
        "This computer's clock is ahead, so your changes cannot be synced. Correct the date and time in the system settings, and Roma sends them.";

    private const string SignInEnded = "Your sign-in has ended.";
    private const string LongAddress = "a.person.with.a.rather.long.address@mail.department.example.com";
    private const string OwnerAddress = "the.owner.of.this.list@mail.department.example.com";

    private readonly FakeServer _server = new();
    private readonly FakeTokenStore _store = new();
    private Account? _account;

    private Syncer Sync => _account!.Sync!;

    /// <summary>Signed in and synced, with a list that is longer than the smallest window.</summary>
    private async Task<Screen> SignedIn(int width, int height)
    {
        MakeAccount = _ => _account = new Account(new SignInServer(FakeServer.Address, _server), _store, Clock, _server.Browser);
        Seed(list =>
        {
            var work = list.AddSection("Work").Id;
            list.AddOneOffItem(Dec22, work, "Call the bank");
            list.AddRoutineItem(Dec22, work, "Practice guitar", TimerSetup.Countdown(15));
            var home = list.AddSection("Home").Id;
            foreach (var title in new[] { "Water the plants", "Sort the mail", "Fix the lamp", "Book the dentist" })
            {
                list.AddOneOffItem(Dec22, home, title);
            }
        });
        var screen = Start(width, height);
        await _account!.SignIn();
        await Until(screen, () => Sync.Status == SyncStatus.Synced);
        return screen;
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

    /// <summary>
    /// Where the things of the list are in the window that a person clicks or types into, top to bottom:
    /// "Check 1" is the second check box. The names a screen reader says would not do, because they carry the counts.
    /// </summary>
    private static Dictionary<string, Point> Places(Screen screen)
    {
        screen.Settle();
        var list = screen.Shown<DayListView>().Single();
        var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        return screen.Shown<Control>(scroller)
            // The scroll bar has buttons of its own, which are not part of the list.
            .Where(c => c is CheckBox or TextBox or Button && c.FindAncestorOfType<ScrollBar>() is null)
            .GroupBy(c => c.Name)
            .SelectMany(sameName => sameName.Select((c, i) => (Key: $"{sameName.Key} {i}", Place: screen.Middle(c))))
            .ToDictionary(c => c.Key, c => c.Place);
    }

    /// <summary>The part of the window a control takes.</summary>
    private static Rect Area(Screen screen, Visual control)
    {
        screen.Settle();
        return new Rect(control.TranslatePoint(default, screen.Window)!.Value, control.Bounds.Size);
    }

    /// <summary>The three things that share the window from top to bottom: the list, the messages and the timer bar.</summary>
    private static (ScrollViewer List, Border Notices, TimerBarView Bar) Parts(Screen screen)
    {
        var list = screen.Shown<DayListView>().Single();
        return (list.GetVisualDescendants().OfType<ScrollViewer>().First(), list.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Notices"),
            screen.Window.GetVisualDescendants().OfType<TimerBarView>().Single());
    }

    /// <summary>The server refuses the next changes, because this computer's clock is ahead.</summary>
    private void RefuseForTheClock() =>
        _server.Answers["/sync/push"] = (HttpStatusCode.Conflict, """{"error":"clock_ahead","message":"Refused by the test."}""");

    /// <summary>The message that the clock is ahead appears, as it does after a sync that the app started by itself.</summary>
    private async Task ClockMessageAppears(Screen screen)
    {
        RefuseForTheClock();
        await Sync.SyncNow();
        screen.Settle();
        Assert.Contains(ClockMessage, screen.Texts);
    }

    private async Task ClockMessageGoes(Screen screen)
    {
        _server.Answers.Clear();
        await Sync.TryAgain();
        screen.Settle();
        Assert.DoesNotContain(ClockMessage, screen.Texts);
    }

    /// <summary>The list on this computer belongs to somebody else than the person signed in: the longest message, with two buttons.</summary>
    private async Task OtherAccountMessageAppears(Screen screen)
    {
        Sql($"UPDATE SyncAccount SET AccountId = '2', Email = '{OwnerAddress}'");
        await Sync.SyncNow();
        screen.Settle();
        Assert.Equal(SyncStatus.OtherAccount, Sync.Status);
    }

    private static void StartTimer(Screen screen)
    {
        screen.Click("Timer for Practice guitar");
        screen.Click("Start the timer for Practice guitar");
        Assert.Equal("Practice guitar | Countdown | 15:00", screen.TimerBar);
    }

    [AvaloniaTheory]
    [InlineData(360, 400)]
    [InlineData(600, 720)]
    [InlineData(1100, 800)]
    public async Task A_sync_message_comes_and_goes_without_moving_a_row(int width, int height)
    {
        var screen = await SignedIn(width, height);
        // A change that waits to be sent, so that the next sync has something the server can refuse.
        screen.Click<CheckBox>("Practice guitar");
        var before = Places(screen);
        var aim = before["Check 0"];

        await ClockMessageAppears(screen);
        Assert.Equal(before, Places(screen));
        // The click that was aimed at the row before the message came still hits the row.
        screen.ClickAt(aim);
        Assert.Equal("[x] Call the bank", screen.Items("Work")[0]);
        // Taken back, so that the count in the header is as wide as before. In a narrow window it decides whether the date wraps.
        screen.Click<CheckBox>("Call the bank");

        await ClockMessageGoes(screen);
        Assert.Equal(before, Places(screen));
        screen.ClickAt(aim);
        Assert.Equal("[x] Call the bank", screen.Items("Work")[0]);
    }

    [AvaloniaTheory]
    [InlineData(360, 400)]
    [InlineData(600, 720)]
    [InlineData(1100, 800)]
    public async Task A_sign_in_message_comes_and_goes_without_moving_a_row(int width, int height)
    {
        var screen = await SignedIn(width, height);
        var before = Places(screen);
        var aim = before["Check 0"];

        // The server ends the sign-in. The next sync finds out.
        _server.Answers["/sync/pull"] = (HttpStatusCode.Unauthorized, "");
        _server.Answers["/connect/token"] = (HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
        Pass(screen, TimeSpan.FromMinutes(1));
        await Sync.SyncNow();
        screen.Settle();
        Assert.Contains(screen.Texts, t => t.StartsWith(SignInEnded, StringComparison.Ordinal));
        Assert.Equal(before, Places(screen));
        screen.ClickAt(aim);
        Assert.Equal("[x] Call the bank", screen.Items("Work")[0]);
        // Taken back, so that the count in the header is as wide as before. In a narrow window it decides whether the date wraps.
        screen.Click<CheckBox>("Call the bank");

        // Signing in again in the browser takes the message away.
        _server.Answers.Clear();
        await _account!.SignIn();
        await Until(screen, () => !_account.HasNotice);
        Assert.DoesNotContain(screen.Texts, t => t.StartsWith(SignInEnded, StringComparison.Ordinal));
        Assert.Equal(before, Places(screen));
        screen.ClickAt(aim);
        Assert.Equal("[x] Call the bank", screen.Items("Work")[0]);
    }

    [AvaloniaTheory]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public async Task A_message_leaves_a_scrolled_list_where_it_is(double scrolled)
    {
        var screen = await SignedIn(360, 400);
        screen.Click<CheckBox>("Practice guitar");
        var list = Parts(screen).List;
        list.Offset = new Vector(0, list.ScrollBarMaximum.Y * scrolled);
        var before = Places(screen);
        Assert.True(list.Offset.Y > 100, $"The list is scrolled by {list.Offset.Y} only.");

        await ClockMessageAppears(screen);
        Assert.Equal(before, Places(screen));

        await ClockMessageGoes(screen);
        Assert.Equal(before, Places(screen));
    }

    [AvaloniaFact]
    public async Task A_list_scrolled_to_its_end_under_a_message_moves_down_by_the_height_of_the_message_when_it_goes()
    {
        var screen = await SignedIn(360, 400);
        screen.Click<CheckBox>("Practice guitar");
        await ClockMessageAppears(screen);
        var (list, notices, _) = Parts(screen);
        list.Offset = new Vector(0, list.ScrollBarMaximum.Y);
        var before = Places(screen);
        var height = Area(screen, notices).Height;
        Assert.True(height > 0 && list.Offset.Y > height, $"The list is scrolled by {list.Offset.Y} and the message has {height}.");

        await ClockMessageGoes(screen);
        var after = Places(screen);
        Assert.Equal(before.Keys, after.Keys);
        Assert.All(before, row =>
        {
            Assert.Equal(row.Value.X, after[row.Key].X, 0.5);
            Assert.Equal(row.Value.Y + height, after[row.Key].Y, 0.5);
        });

        // The last row is still in view and can be clicked where it is now.
        var last = screen.Middle(screen.CheckBox("Book the dentist"));
        Assert.True(Area(screen, list).Contains(last), $"The last row at {last} is outside the list at {Area(screen, list)}.");
        screen.ClickAt(last);
        Assert.Equal("[x] Book the dentist", screen.Items("Home")[^1]);
    }

    [AvaloniaFact]
    public async Task The_keyboard_stays_in_the_field_a_person_types_into_and_the_next_key_shows_it_again()
    {
        var screen = await SignedIn(360, 400);
        screen.Click<CheckBox>("Call the bank");
        screen.Type("New item in Home", "Buy sta");
        var field = screen.TextBox("New item in Home");
        // The person has the field at the lower edge of the list, where the message is about to be.
        var list = Parts(screen).List;
        list.Offset += new Vector(0, Area(screen, field).Bottom - Area(screen, list).Bottom + 2);
        var place = screen.Middle(field);
        Assert.True(Area(screen, list).Contains(Area(screen, field)), $"The field at {Area(screen, field)} is outside the list at {Area(screen, list)}.");

        await ClockMessageAppears(screen);
        Assert.Same(field, screen.Focused);
        Assert.Equal("Buy sta", field.Text);
        Assert.Equal(place, screen.Middle(field));
        Assert.False(Area(screen, list).Contains(place), "The field is still in view, so this test shows nothing.");

        // Nothing has moved by itself. The person's own next key brings the line they type in back into view.
        screen.Type("mps");
        Assert.Equal("Buy stamps", field.Text);
        Assert.True(Area(screen, list).Contains(screen.Middle(field)), $"The field at {Area(screen, field)} is outside the list at {Area(screen, list)}.");
    }

    [AvaloniaFact]
    public async Task The_keyboard_reaches_a_message_after_the_list_and_before_the_timer_bar()
    {
        var screen = await SignedIn(600, 720);
        StartTimer(screen);
        screen.Click<CheckBox>("Call the bank");
        await ClockMessageAppears(screen);

        screen.Button("Add section").Focus(NavigationMethod.Tab);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Close the sync message", screen.FocusedName);
        Assert.True(screen.HasFocusOutline);
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Pause the timer", screen.FocusedName);
        screen.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Equal("Close the sync message", screen.FocusedName);
        screen.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Equal("Add section", screen.FocusedName);

        // A screen reader is told about the message. Its Close button works with the keyboard,
        // and the focus then goes to the account button, as it did before the message had this place.
        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Polite", AutomationProperties.GetLiveSetting(screen.Shown<TextBlock>().Single(t => t.Text == ClockMessage)).ToString());
        screen.Press(PhysicalKey.Enter);
        Assert.DoesNotContain(ClockMessage, screen.Texts);
        Assert.Equal("Account, signed in as " + FakeServer.Person, screen.FocusedName);

        // It works with the mouse too, and that moves no row.
        _server.Answers["/sync/push"] = (HttpStatusCode.BadRequest, """{"error":"invalid_value","message":"Refused by the test."}""");
        await Sync.SyncNow();
        screen.Settle();
        Assert.True(Sync.HasNotice);
        var before = Places(screen);
        screen.Click("Close the sync message");
        Assert.False(Sync.HasNotice);
        Assert.Equal(before, Places(screen));
    }

    [AvaloniaTheory]
    [InlineData(360, 400)]
    [InlineData(600, 720)]
    [InlineData(1100, 800)]
    public async Task The_longest_message_covers_neither_the_list_nor_the_timer_bar_and_leaves_the_list_its_room(int width, int height)
    {
        _server.Email = LongAddress;
        var screen = await SignedIn(width, height);
        StartTimer(screen);
        var before = Places(screen);

        await OtherAccountMessageAppears(screen);
        Assert.Equal(before, Places(screen));
        var (list, notices, bar) = Parts(screen);
        var (listArea, noticeArea, barArea) = (Area(screen, list), Area(screen, notices), Area(screen, bar));
        var window = new Rect(screen.Window.ClientSize);

        // From top to bottom, each in its own part of the window.
        Assert.True(window.Contains(listArea) && window.Contains(noticeArea) && window.Contains(barArea), $"Outside the window: {listArea}, {noticeArea}, {barArea}.");
        Assert.True(listArea.Bottom <= noticeArea.Top && noticeArea.Bottom <= barArea.Top, $"Not one below the other: {listArea}, {noticeArea}, {barArea}.");
        Assert.True(noticeArea.Height > 0 && listArea.Height >= noticeArea.Height, $"The list has {listArea.Height} and the message {noticeArea.Height}.");

        // The message and its buttons fit across the window, and each button can be reached and seen with the keyboard alone.
        foreach (var control in screen.Shown<Control>(notices).Where(c => c is Button or TextBlock))
        {
            var area = Area(screen, control);
            Assert.True(area.X >= 0 && area.Right <= window.Width, $"\"{Screen.SpokenName(control)}\" spans {area.X} to {area.Right}.");
        }

        screen.Button("Add section").Focus(NavigationMethod.Tab);
        foreach (var name in new[] { "Sign out and keep the lists apart", $"Add this list to {LongAddress}" })
        {
            screen.Press(PhysicalKey.Tab);
            Assert.Equal(name, screen.FocusedName);
            Assert.True(noticeArea.Contains(Area(screen, screen.Focused!)), $"\"{name}\" at {Area(screen, screen.Focused!)} is not in view in {noticeArea}.");
        }

        screen.Press(PhysicalKey.Tab);
        Assert.Equal("Pause the timer", screen.FocusedName);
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
        _server.Email = LongAddress;
        var screen = await SignedIn(width, height);
        screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        Draw("none");

        screen.Click<CheckBox>("Call the bank");
        await ClockMessageAppears(screen);
        Draw("clock");

        StartTimer(screen);
        Draw("clock-and-timer");

        await ClockMessageGoes(screen);
        await OtherAccountMessageAppears(screen);
        Draw("other-account-and-timer");
        screen.Click("Stop the timer");
        Draw("other-account");

        _server.Answers["/connect/token"] = (HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
        screen = Start(width, height);
        screen.Window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        await Until(screen, () => _account!.HasNotice);
        Draw("sign-in-ended");

        void Draw(string state)
        {
            var frame = Screenshots.Capture(screen, $"notice-{state}-{theme.ToLowerInvariant()}-{width}x{height}");
            Assert.Equal(width, frame.PixelSize.Width);
            Assert.Equal(theme == "Dark" ? 0x1C1917 : 0xFAF7F5, Screenshots.ColourAt(frame, 3, 3));
        }
    }
}
