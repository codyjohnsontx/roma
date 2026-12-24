using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Roma.App;

public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
        // Seen on the way down to the control they are meant for, so a control that handles them cannot hide them.
        AddHandler(KeyDownEvent, (_, _) => UsingKeyboard = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => UsingKeyboard = false, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>The window was last used with the keyboard, not with the mouse.</summary>
    public bool UsingKeyboard { get; private set; }

    /// <summary>
    /// How to move the focus from code inside this view: with the focus outline while the keyboard is in use,
    /// and without it after a mouse click, when the outline would only be noise.
    /// </summary>
    internal static NavigationMethod FocusMethod(Visual from) =>
        from.FindAncestorOfType<MainView>(includeSelf: true) is { UsingKeyboard: false } ? NavigationMethod.Pointer : NavigationMethod.Directional;
}
