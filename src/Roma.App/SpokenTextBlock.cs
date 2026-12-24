using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Roma.App;

/// <summary>
/// Text that a screen reader can say differently from how it is drawn: "1h 50m" is drawn and "1 hour 50 minutes" is said.
/// A plain text block always says what it draws, and says nothing when its text is made of runs.
/// Set <c>AutomationProperties.Name</c> to what should be said. It looks and is styled like any text block.
/// </summary>
public class SpokenTextBlock : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(SpokenTextBlock owner) : TextBlockAutomationPeer(owner)
    {
        protected override string? GetNameCore() =>
            AutomationProperties.GetName(Owner) is { Length: > 0 } name ? name : base.GetNameCore();
    }
}
