using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Roma.App.Tests;

/// <summary>
/// Drives a window the way a person does: it finds controls by the name a screen reader says,
/// clicks them with the mouse, types and presses keys, and reads back what the window shows.
/// </summary>
internal sealed class Screen(Window window)
{
    public Window Window { get; } = window;

    public string Date => Named<TextBlock>("Date").Text!;
    public string Progress => Named<TextBlock>("Progress").Text!;
    public string? SaveError => Shown<TextBlock>().SingleOrDefault(t => t.Name == "SaveError")?.Text;

    /// <summary>
    /// The timer bar as shown: "Stretch | Countdown | 24:59", or null when there is no bar.
    /// A timer that another computer runs ends with what the bar says about that: "Stretch | Countdown | 24:59 | On another computer".
    /// </summary>
    public string? TimerBar
    {
        get
        {
            Settle();
            string[] parts = ["TimerTitle", "TimerPhase", "TimeLeft", "TimerElsewhere"];
            var shown = parts.Select(name => Shown<TextBlock>().SingleOrDefault(t => t.Name == name)?.Text).ToList();
            return shown[0] is null ? null : string.Join(" | ", shown.Take(3).Concat(shown.Skip(3).OfType<string>()));
        }
    }

    /// <summary>The title of the open timer picker, or null when it is closed.</summary>
    public string? PickerTitle => ShownText("PickerTitle");

    /// <summary>What the picker says is wrong with a typed length, or null.</summary>
    public string? PickerProblem => ShownText("PickerProblem");

    /// <summary>What the picker says about the timer that Start would stop, or null.</summary>
    public string? PickerStops => ShownText("PickerStops");

    /// <summary>The presets and the Countdown or Rounds switch that show as chosen in the picker, by their screen reader names.</summary>
    public IReadOnlyList<string> Chosen
    {
        get
        {
            Settle();
            return [.. Shown<RadioButton>().Where(r => r.IsChecked == true).Select(SpokenName)];
        }
    }

    /// <summary>The section headers from top to bottom, as shown: "Work 1/3". In the past days these are the months.</summary>
    public IReadOnlyList<string> Sections => [.. SectionBoxes().Select(Header)];

    /// <summary>What the sections ask before they are deleted, and what the items without a section ask, top to bottom.</summary>
    public IReadOnlyList<string> SectionQuestions
    {
        get
        {
            Settle();
            return [.. Shown<TextBlock>().Where(t => t.Name == "SectionQuestion").Select(t => t.Text!)];
        }
    }

    /// <summary>The date and the progress line of the past day that is open.</summary>
    public string PastDate => Named<TextBlock>("PastDate").Text!;
    public string PastProgress => Named<TextBlock>("PastProgress").Text!;

    /// <summary>The past days to pick from, top to bottom, as shown: "Monday, December 21 | 2 of 4 done · 1h 50m logged".</summary>
    public IReadOnlyList<string> PastDays
    {
        get
        {
            Settle();
            return [.. DayButtons().Select(b => string.Join(" | ", Shown<TextBlock>(b).Select(Text)))];
        }
    }

    public Control? Focused => Window.FocusManager?.GetFocusedElement() as Control;

    /// <summary>The name a screen reader says for the control that has the keyboard focus.</summary>
    public string? FocusedName => Focused is { } control ? SpokenName(control) : null;

    /// <summary>The focus outline is drawn, which it is for a control that got the focus from the keyboard.</summary>
    public bool HasFocusOutline => Focused!.Classes.Contains(":focus-visible");

    public static string SpokenName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    /// <summary>
    /// The item rows of a section from top to bottom, as shown: the check, the title and each tag,
    /// for example "[x] Stretch | every day | 10 min". Empty when the section is collapsed.
    /// A past day's rows end with the logged time when there is any: "[x] Stretch | every day | 25m".
    /// </summary>
    public IReadOnlyList<string> Items(string section) =>
    [
        .. Shown<Border>(SectionBox(section))
            .Where(row => row.Classes.Contains("row"))
            .Select(row => (Row: row, Check: Shown<CheckBox>(row).SingleOrDefault(c => c.Name == "Check")))
            .Where(r => r.Check is not null)
            .Select(r => string.Join(" | ", new[] { (r.Check!.IsChecked == true ? "[x] " : "[ ] ") + Shown<TextBlock>(r.Row).Single(t => t.Name == "Title").Text }
                .Concat(Shown<Border>(r.Row).Where(b => b.Classes.Contains("tag")).Select(tag => ((TextBlock)tag.Child!).Text))
                .Concat(Shown<TextBlock>(r.Row).Where(t => t.Name == "Time").Select(t => t.Text)))),
    ];

    /// <summary>The days done and weekly time shown on an item of today's list, or null when it shows none.</summary>
    public string? Streak(string title)
    {
        Settle();
        var row = Shown<Border>().Single(b => b.Classes.Contains("row") && Shown<TextBlock>(b).Any(t => t.Name == "Title" && t.Text == title));
        return Shown<TextBlock>(row).SingleOrDefault(t => t.Name == "Streak")?.Text;
    }

    /// <summary>Clicks the past day whose row starts with this date, such as "Monday, December 21".</summary>
    public void OpenPastDay(string date) => Click(DayButton(date));

    /// <summary>Goes from an open past day back to the days and opens another one.</summary>
    public void OpenAnotherPastDay(string date)
    {
        Click("Back to past days");
        OpenPastDay(date);
    }

    public Button DayButton(string date)
    {
        Settle();
        return DayButtons().Single(b => SpokenName(b).StartsWith(date + ",", StringComparison.Ordinal));
    }

    /// <summary>Every visible text in the window, top to bottom.</summary>
    public IReadOnlyList<string> Texts => [.. Shown<TextBlock>().Select(Text).Where(t => t.Length > 0)];

    /// <summary>The visible control of this type with this screen reader name. Fails unless there is exactly one.</summary>
    public T Find<T>(string name)
        where T : Control
    {
        Settle();
        var found = Shown<T>().Where(c => SpokenName(c) == name).ToList();
        Assert.True(found.Count == 1, $"Expected one visible {typeof(T).Name} named \"{name}\" but found {found.Count}. Visible: {string.Join(", ", Shown<T>().Select(SpokenName))}");
        return found[0];
    }

    public bool Has<T>(string name)
        where T : Control
    {
        Settle();
        return Shown<T>().Any(c => SpokenName(c) == name);
    }

    public Button Button(string name) => Find<Button>(name);

    public CheckBox CheckBox(string name) => Find<CheckBox>(name);

    public TextBox TextBox(string name) => Find<TextBox>(name);

    /// <summary>Clicks the middle of a button or check box with the mouse.</summary>
    public void Click<T>(string name)
        where T : Control => Click(Find<T>(name));

    public void Click(string buttonName) => Click<Button>(buttonName);

    public void Click(Control control)
    {
        control.BringIntoView();
        Settle();
        var middle = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)!.Value;
        Assert.True(new Rect(Window.ClientSize).Contains(middle), $"{SpokenName(control)} is outside the window.");
        Window.MouseMove(middle);
        Window.MouseDown(middle, MouseButton.Left);
        Window.MouseUp(middle, MouseButton.Left);
        Settle();
    }

    /// <summary>The middle of a control, as a place in the window, wherever the list is scrolled to.</summary>
    public Point Middle(Control control)
    {
        Settle();
        return control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)!.Value;
    }

    /// <summary>Clicks a place in the window with the mouse, whatever is there now, as a person does who aimed a moment ago.</summary>
    public void ClickAt(Point place)
    {
        Window.MouseMove(place);
        Window.MouseDown(place, MouseButton.Left);
        Window.MouseUp(place, MouseButton.Left);
        Settle();
    }

    /// <summary>Clicks into a text box and types.</summary>
    public void Type(string textBoxName, string text)
    {
        Click(TextBox(textBoxName));
        Type(text);
    }

    /// <summary>Clicks into a text box and types over what it holds.</summary>
    public void Replace(string textBoxName, string text)
    {
        var box = TextBox(textBoxName);
        Click(box);
        box.SelectAll();
        Type(text);
    }

    /// <summary>Types into whatever has the keyboard focus.</summary>
    public void Type(string text)
    {
        Window.KeyTextInput(text);
        Settle();
    }

    public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPressQwerty(key, modifiers);
        Window.KeyReleaseQwerty(key, modifiers);
        Settle();
    }

    /// <summary>Lets pending bindings, layout and drawing finish.</summary>
    public void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    public IEnumerable<T> Shown<T>(Visual? within = null)
        where T : Control =>
        (within ?? Window).GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);

    private string? ShownText(string name)
    {
        Settle();
        return Shown<TextBlock>().SingleOrDefault(t => t.Name == name)?.Text;
    }

    private T Named<T>(string name)
        where T : Control
    {
        Settle();
        return Shown<T>().Single(c => c.Name == name);
    }

    private IEnumerable<Border> SectionBoxes()
    {
        Settle();
        return Shown<Border>().Where(b => b.Classes.Contains("section"));
    }

    private Border SectionBox(string section) =>
        SectionBoxes().Single(box => Header(box) == section || Header(box).StartsWith(section + " ", StringComparison.Ordinal));

    private IEnumerable<Button> DayButtons() => Shown<Button>().Where(b => b.Name == "Day");

    private string Header(Border sectionBox) =>
        Shown<Button>(sectionBox).SingleOrDefault(b => b.Name == "Toggle") is { } toggle
            ? Text(Shown<TextBlock>(toggle).Single())
            : Shown<TextBox>(sectionBox).SingleOrDefault(b => b.Name == "RenameBox") is { } box
                ? box.Text!
                // The past days have plain headers: a section of a past day, or a month of days.
                : Text(Shown<TextBlock>(sectionBox).First(t => t.Name is "SectionName" or "MonthName"));

    private static string Text(TextBlock block) =>
        block.Inlines is { Count: > 0 } inlines ? string.Concat(inlines.OfType<Run>().Select(r => r.Text)) : block.Text ?? "";
}
