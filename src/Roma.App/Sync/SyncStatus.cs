namespace Roma.App.Sync;

/// <summary>How sync stands. The status line in the account menu shows it.</summary>
public enum SyncStatus
{
    /// <summary>Nobody is signed in, so nothing is synced and nothing is shown.</summary>
    Off,

    Syncing,

    /// <summary>The server has not answered for a while. The free host puts it to sleep, and waking it takes about a minute.</summary>
    WakingServer,

    Synced,

    /// <summary>The server cannot be reached.</summary>
    Offline,

    /// <summary>The server is starting or has a problem.</summary>
    ServerTrouble,

    /// <summary>The list on this computer belongs to another account. Nothing is synced until the person decides.</summary>
    OtherAccount,

    /// <summary>The server refused changes because this computer's clock is ahead.</summary>
    WrongClock,

    /// <summary>The account may no longer use the server.</summary>
    NotAllowed,

    /// <summary>The server does not know something this version of Roma sent.</summary>
    ServerTooOld,

    /// <summary>This version of Roma does not know something the server sent.</summary>
    AppTooOld,

    /// <summary>The server refused a change for good, or sync itself went wrong here.</summary>
    Problem,
}
