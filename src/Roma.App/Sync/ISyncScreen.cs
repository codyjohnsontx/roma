namespace Roma.App.Sync;

/// <summary>What sync needs from the screen. Both are called on the screen's thread.</summary>
public interface ISyncScreen
{
    /// <summary>
    /// Shows what sync has stored. It must leave the keyboard focus, typed text and an open picker alone.
    /// Returns false when it cannot do that now, and then sync asks again later.
    /// </summary>
    bool ShowPulled();

    /// <summary>Stops the timer that runs on this computer, which logs its time. Returns false when none runs.</summary>
    bool StopTimer();
}
