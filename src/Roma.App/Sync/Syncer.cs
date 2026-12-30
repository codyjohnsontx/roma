using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using Microsoft.EntityFrameworkCore;
using Roma.App.Days;
using Roma.App.SignIn;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Roma.Storage;

namespace Roma.App.Sync;

/// <summary>
/// Keeps the list on this computer and the one on the server the same while somebody is signed in: it sends the rows
/// that wait, then fetches what is new. The screen always works from the local database and never waits for this.
/// With nobody signed in it does nothing at all: no request, no timer, no status.
/// It belongs to the screen's thread. The database is used on another one.
/// </summary>
public sealed class Syncer : ObservableObject
{
    /// <summary>The wait after a change, so that a few changes in a row go together.</summary>
    public static readonly TimeSpan ChangeDelay = TimeSpan.FromSeconds(3);

    /// <summary>The time between two syncs when nothing changes here.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>How long an answer may take before the status says that the server is waking.</summary>
    public static readonly TimeSpan WakingAfter = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The longest time without a look at the clock. A timer stands still while the computer sleeps,
    /// so a look that comes much too late means that the computer has just woken.
    /// </summary>
    public static readonly TimeSpan Beat = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How far this computer's clock may be behind the server's before the day list says so.
    /// It is as far as the server lets a clock be ahead before it refuses the changes.
    /// </summary>
    public static readonly TimeSpan MaxClockLag = PushRequest.MaxClockLead;

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ClockJump = TimeSpan.FromMinutes(1);

    private readonly Account _account;
    private readonly LocalSyncStore _store;
    private readonly TimeProvider _time;
    private readonly SyncServer _server;

    private CancellationTokenSource? _signedIn;
    private ITimer? _timer;
    private Task? _running;
    private bool _runAgain;
    private bool _changedWhileRunning;
    private bool _isScreenBehind;
    // The account and server version that the screen shows, or will show once it is no longer behind.
    private (string AccountId, long Since)? _screenVersion;
    private bool _isPushHalted;
    private int _failures;
    private DateTimeOffset _lastBeat;
    private DateTimeOffset? _due;

    private SyncStatus _status;
    private SyncAccount? _list;
    private SyncStatus? _trouble;
    private SyncStatus? _closedTrouble;
    private bool _hasStoppedTimer;
    private bool _isClockBehind;
    private bool _hasClosedClockBehind;
    private bool _canTryAgain;

    public Syncer(Account account, LocalSyncStore store, TimeProvider time)
    {
        _account = account;
        _store = store;
        _time = time;
        _server = new SyncServer(account.Server.Http);
        account.Sync = this;
        account.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Account.State))
            {
                FollowAccount();
            }
        };
        FollowAccount();
    }

    /// <summary>Set once there is a screen.</summary>
    public ISyncScreen? Screen { get; set; }

    public SyncStatus Status
    {
        get => _status;
        private set
        {
            Set(ref _status, value);
            StatusChanged();
        }
    }

    /// <summary>The status line, such as "Synced 2 min ago".</summary>
    public string StatusText => Status switch
    {
        SyncStatus.Off => "",
        SyncStatus.Syncing => "Syncing",
        SyncStatus.WakingServer => "Waking server",
        SyncStatus.Synced => $"Synced {Ago()}",
        SyncStatus.Offline => "Offline",
        SyncStatus.ServerTrouble => "Waiting for the server",
        SyncStatus.ServerTooOld => "Some changes are not synced",
        SyncStatus.Problem => "Sync has a problem",
        _ => "Not syncing",
    };

    /// <summary>What the status means for the person, or null when there is nothing to add.</summary>
    public string? Detail => Status switch
    {
        SyncStatus.WakingServer => "It can take a minute. Your list works meanwhile.",
        // Without an access token the sign-in knows best what went wrong.
        SyncStatus.Offline => $"{_account.Message ?? "Your changes are kept on this computer and sent later."}{LastSyncedText()}",
        SyncStatus.ServerTrouble => $"{_account.Message ?? "It is starting or has a problem. Roma tries again by itself."}{LastSyncedText()}",
        SyncStatus.ServerTooOld => "The server is older than this version of Roma. Your changes are kept here and sent once it is updated.",
        _ => Explain(Status),
    };

    /// <summary>The menu offers to sync at once, because the last try did not work. It stays so until another try has worked.</summary>
    public bool CanTryAgain
    {
        get => _canTryAgain;
        private set => Set(ref _canTryAgain, value);
    }

    /// <summary>
    /// What the day list says about sync, or null. It is only for what the person should know or decide:
    /// being offline is normal and stays in the menu.
    /// </summary>
    public string? Notice => OpenTrouble is { } trouble
        ? Explain(trouble)
        : IsClockBehindOpen
            ? "This computer's clock is behind, so a change made here can be replaced by an older one from another of your computers. "
                + "Correct the date and time in the system settings."
            : _hasStoppedTimer
                ? "Your timer was stopped, because a timer is already running on another of your computers. Its focus time until then is logged."
                : null;

    public bool HasNotice => Notice is not null;

    /// <summary>The notice only tells what happened. Nothing is wrong.</summary>
    public bool IsNews => HasNotice && OpenTrouble is null && !IsClockBehindOpen;

    /// <summary>The notice asks whether the list should go to the account that is signed in now.</summary>
    public bool IsAskingWhoseList => _trouble == SyncStatus.OtherAccount;

    public bool CanCloseNotice => !IsAskingWhoseList;

    public string UseThisListText => $"Add this list to {Me}";

    /// <summary>What is wrong and has not been closed by the person.</summary>
    private SyncStatus? OpenTrouble => _trouble != _closedTrouble ? _trouble : null;

    /// <summary>The clock is far behind the server's, and the person has not closed the notice about it. Sync goes on all the same.</summary>
    private bool IsClockBehindOpen => _isClockBehind && !_hasClosedClockBehind;

    /// <summary>When the list was last synced with the account that is signed in now, or null.</summary>
    private DateTimeOffset? LastSynced => _list is { } list && list.Id == _account.AccountId ? list.LastSyncedAtUtc : null;

    private string Me => _account.Email ?? "this account";

    /// <summary>A change was saved. It is sent in a few seconds.</summary>
    public void OnLocalChange()
    {
        _changedWhileRunning = true;
        // While the server cannot be reached the next try is already set, and changes do not make it come sooner.
        if (_due is { } due && _failures == 0 && _time.GetUtcNow() + ChangeDelay < due)
        {
            SetDue(ChangeDelay);
        }
    }

    /// <summary>
    /// Looks at the clock: syncs when it is time to, and at once when the computer has slept or its clock was set.
    /// </summary>
    public void CatchUp()
    {
        if (_signedIn is null)
        {
            return;
        }

        var now = _time.GetUtcNow();
        var passed = now - _lastBeat;
        _lastBeat = now;
        if (_isScreenBehind)
        {
            ShowPulled();
        }

        var hasJumped = passed > Beat + ClockJump || passed < -ClockJump;
        if (hasJumped)
        {
            _failures = 0;
        }

        // A sync that is running may have slept through its own answer. After trouble that only the person can end, nothing is due.
        if (_due is { } due ? hasJumped || now >= due : hasJumped && _running is not null)
        {
            _ = SyncNow();
        }

        // The minutes in "Synced 2 min ago".
        StatusChanged();
        SetTimer();
    }

    /// <summary>Syncs now, whatever stopped it before. Returns when that has worked or failed.</summary>
    public async Task TryAgain()
    {
        if (_signedIn is null)
        {
            return;
        }

        _isPushHalted = false;
        _closedTrouble = null;
        _failures = 0;
        try
        {
            if (_account.AccountId is { } id)
            {
                await Task.Run(() => _store.RetryRefused(id));
            }
        }
        catch (Exception e) when (IsLocalTrouble(e) || e is OtherAccountException)
        {
            // The sync below finds the same trouble and shows it.
        }

        await SyncNow();
    }

    /// <summary>The person's answer that the list on this computer belongs in the account that is signed in now.</summary>
    public async Task UseThisList()
    {
        if (!IsAskingWhoseList || _account.AccountId is not { } id)
        {
            return;
        }

        var email = _account.Email;
        try
        {
            await Task.Run(() => _store.HandOver(id, email));
        }
        catch (Exception e) when (IsLocalTrouble(e))
        {
            Log(e.Message);
            return;
        }

        SetTrouble(null);
        await SyncNow();
    }

    public void CloseNotice()
    {
        if (OpenTrouble is not null)
        {
            _closedTrouble = _trouble;
        }
        else if (IsClockBehindOpen)
        {
            _hasClosedClockBehind = true;
        }
        else
        {
            _hasStoppedTimer = false;
        }

        NoticeChanged();
    }

    /// <summary>Ends sync for good, when the window closes.</summary>
    public void Stop()
    {
        _signedIn?.Cancel();
        _signedIn = null;
        _due = null;
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>Syncs now. If a sync is running, another one follows it. Returns when both are done.</summary>
    internal Task SyncNow()
    {
        if (_signedIn is null)
        {
            return Task.CompletedTask;
        }

        if (_running is not null)
        {
            _runAgain = true;
            return _running;
        }

        return _running = RunAll();
    }

    private void FollowAccount()
    {
        if (_account.IsSignedIn == _signedIn is not null)
        {
            return;
        }

        if (!_account.IsSignedIn)
        {
            Stop();
            _list = null;
            _hasStoppedTimer = false;
            _isClockBehind = false;
            _hasClosedClockBehind = false;
            _closedTrouble = null;
            SetTrouble(null);
            CanTryAgain = false;
            Status = SyncStatus.Off;
            return;
        }

        _signedIn = new CancellationTokenSource();
        _failures = 0;
        _isPushHalted = false;
        _lastBeat = _time.GetUtcNow();
        _timer = _time.CreateTimer(_ => Dispatcher.UIThread.Post(CatchUp), null, Beat, Timeout.InfiniteTimeSpan);
        Status = SyncStatus.Syncing;
        _ = SyncNow();
    }

    private async Task RunAll()
    {
        // The caller stores this task first.
        await Task.Yield();
        try
        {
            do
            {
                _runAgain = false;
                await Run();
            }
            while (_runAgain && _signedIn is not null);
        }
        finally
        {
            _running = null;
        }
    }

    private async Task Run()
    {
        if (_signedIn is not { } signedIn)
        {
            return;
        }

        var cancel = signedIn.Token;
        _due = null;
        _changedWhileRunning = false;
        Status = SyncStatus.Syncing;
        SyncStatus result;
        var isBroken = false;
        try
        {
            result = await Sync(cancel);
        }
        catch (SyncUnreachableException e)
        {
            result = e.IsOffline ? SyncStatus.Offline : SyncStatus.ServerTrouble;
        }
        catch (OtherAccountException)
        {
            // Another open copy of Roma has given the list to another account. The next sync finds out whose it is.
            result = SyncStatus.ServerTrouble;
        }
        catch (SyncRefusedException e)
        {
            Log(e.Error);
            result = e.Error.Error == SyncErrors.NotAllowed ? SyncStatus.NotAllowed : SyncStatus.Problem;
        }
        catch (SyncException e)
        {
            Log(e.Error);
            result = SyncStatus.AppTooOld;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            // Nothing that goes wrong in the background may close the app or end sync until the next start.
            Log(e.Message);
            result = SyncStatus.Problem;
            isBroken = true;
        }

        if (cancel.IsCancellationRequested)
        {
            return;
        }

        Finish(result, isBroken);
    }

    private void Finish(SyncStatus result, bool isBroken)
    {
        var isUnreachable = result is SyncStatus.Offline or SyncStatus.ServerTrouble;
        _failures = isUnreachable || isBroken ? _failures + 1 : 0;
        if (!isUnreachable)
        {
            // Being offline says nothing about earlier trouble, so that stays on screen.
            SetTrouble(result is SyncStatus.Synced or SyncStatus.ServerTooOld ? null : result);
        }

        Status = result;
        CanTryAgain = result is not (SyncStatus.Synced or SyncStatus.OtherAccount);
        if (result is SyncStatus.NotAllowed or SyncStatus.OtherAccount)
        {
            // Only the person can change this: with Try again, an answer, or another sign-in.
            return;
        }

        SetDue(_failures > 0
            ? TimeSpan.FromTicks(Math.Min(Interval.Ticks, FirstRetry.Ticks << Math.Min(_failures - 1, 10)))
            : _changedWhileRunning && result == SyncStatus.Synced ? ChangeDelay : Interval);
    }

    private async Task<SyncStatus> Sync(CancellationToken cancel)
    {
        // Before the server is asked, so that the status can tell the time of the last sync when it cannot be reached.
        _list = await Task.Run(_store.GetAccount, cancel);
        var access = await Waiting(() => GetAccess(cancel));
        var email = _account.Email;
        var isMine = await Task.Run(() => _store.Claim(access.AccountId, email), cancel);
        var list = (await Task.Run(_store.GetAccount, cancel))!;
        _list = list;
        if (!isMine)
        {
            ShowPulled();
            return SyncStatus.OtherAccount;
        }

        var trouble = await Push(access.AccountId, cancel);
        if (await Pull(access.AccountId, cancel))
        {
            trouble = await Push(access.AccountId, cancel);
        }

        trouble ??= await Task.Run(() => _store.HasRefused(access.AccountId), cancel) ? SyncStatus.Problem : null;
        if (trouble is null)
        {
            await Task.Run(() => _store.SetSynced(access.AccountId), cancel);
            _list = list with { LastSyncedAtUtc = _time.GetUtcNow().UtcDateTime };
        }

        return trouble ?? SyncStatus.Synced;
    }

    /// <summary>Sends the rows that wait. Returns what keeps some of them here, or null when all have been sent.</summary>
    private async Task<SyncStatus?> Push(string accountId, CancellationToken cancel)
    {
        var maxRows = PushRequest.MaxRows;
        Guid? refusedTimer = null;
        var hasRestamped = false;
        while (!_isPushHalted)
        {
            var rows = maxRows;
            if (await Task.Run(() => _store.NextPush(accountId, rows), cancel) is not { } batch)
            {
                return null;
            }

            try
            {
                await Ask(accountId, async token =>
                {
                    await _server.Push(token, batch.Request, cancel);
                    return true;
                }, cancel);
                await Task.Run(() => _store.MarkSent(accountId, batch.Rows), CancellationToken.None);
                // Another open copy of Roma on this computer may have made some of these changes.
                _isScreenBehind = true;
            }
            catch (SyncRefusedException e) when (e.Error.Error != SyncErrors.NotAllowed)
            {
                Log(e.Error);
                _isScreenBehind = true;
                var row = batch.Rows.Count == 1 ? batch.Rows[0] : batch.Rows.FirstOrDefault(r => r.Id == e.Error.Id && r.Table.Name == e.Error.Table);
                switch (e.Error.Error)
                {
                    case SyncErrors.TooLarge when batch.Rows.Count > 1:
                        maxRows = batch.Rows.Count / 2;
                        break;
                    case SyncErrors.TooLarge or SyncErrors.InvalidValue when row is not null:
                        // One bad row must not hold back all the others.
                        await Task.Run(() => _store.MarkRefused(accountId, row), cancel);
                        break;
                    case SyncErrors.OtherDevice when row is not null:
                        await Task.Run(() => _store.MarkSent(accountId, [row]), cancel);
                        break;
                    case SyncErrors.ClockAhead when !hasRestamped && await Task.Run(() => _store.RestampFromFuture(accountId), cancel):
                        hasRestamped = true;
                        ShowPulled();
                        break;
                    case SyncErrors.ClockAhead:
                        return SyncStatus.WrongClock;
                    case SyncErrors.TimerRunning when RunningTimer(batch) is { } timer && timer != refusedTimer:
                        refusedTimer = timer;
                        if (Screen is { } screen && (screen.StopTimer(timer) || (screen.ShowPulled() && screen.StopTimer(timer))))
                        {
                            _hasStoppedTimer = true;
                            NoticeChanged();
                        }

                        // Otherwise the person stopped it while the push was on its way, and the next push says so.
                        break;
                    case SyncErrors.TimerRunning:
                        throw new SyncUnreachableException(isOffline: false, e);
                    case SyncErrors.UnknownField:
                        return SyncStatus.ServerTooOld;
                    default:
                        _isPushHalted = true;
                        break;
                }
            }
        }

        return SyncStatus.Problem;
    }

    private static Guid? RunningTimer(PushBatch batch) => batch.Rows.FirstOrDefault(r =>
        r.Table.Name == nameof(TimerRun) && r.Fields[nameof(TimerRun.State)].Value is TimerRunState.Running)?.Id;

    /// <summary>
    /// Fetches everything new. Returns true when the server did not know this computer's version:
    /// then everything was fetched from the beginning and every row waits to be sent again.
    /// </summary>
    private async Task<bool> Pull(string accountId, CancellationToken cancel)
    {
        var hasStartedOver = false;
        var outdated = 0;
        try
        {
            while (true)
            {
                if (await Task.Run(_store.GetAccount, cancel) is not { } list || list.Id != accountId)
                {
                    throw new OtherAccountException();
                }

                // Another open copy of Roma on this computer may have pulled since the screen was last read.
                _isScreenBehind |= _screenVersion != (accountId, list.Since);
                _screenVersion = (accountId, list.Since);

                PullReply page;
                try
                {
                    (page, var sentAt) = await Ask(accountId, token => _server.Pull(token, list.Since, cancel), cancel);
                    // The person may have signed out in the instant after the answer came. Then nothing is said.
                    if (!cancel.IsCancellationRequested)
                    {
                        CompareClock(sentAt);
                    }
                }
                catch (SyncRefusedException e) when (e.Error.Error == SyncErrors.UnknownVersion && !hasStartedOver)
                {
                    Log(e.Error);
                    await Task.Run(() => _store.StartOver(accountId), cancel);
                    hasStartedOver = true;
                    continue;
                }

                var result = await Task.Run(() => _store.ApplyPull(accountId, list.Since, page), CancellationToken.None);
                _isScreenBehind |= result == PullResult.Changed;
                if (result == PullResult.Outdated)
                {
                    if (++outdated == 5)
                    {
                        throw new SyncUnreachableException(isOffline: false);
                    }
                }
                else
                {
                    _screenVersion = (accountId, page.ServerVersion);
                    // Another open copy of Roma may have sent these rows, so the database can have them while the screen does not.
                    _isScreenBehind |= page.Rows.Count > 0;
                    if (!page.HasMore)
                    {
                        return hasStartedOver;
                    }
                }
            }
        }
        finally
        {
            if (_isScreenBehind)
            {
                ShowPulled();
            }
        }
    }

    private void ShowPulled() => _isScreenBehind = Screen?.ShowPulled() != true;

    /// <summary>
    /// Compares this computer's clock, read now, with the time the server put on an answer that has just come.
    /// The server wrote that time before the answer got here, so a slow answer, or a computer that slept before it read the answer,
    /// makes the clock look less far behind and never further. An answer without a time says nothing, so nothing is shown then.
    /// The notice only informs: no change time and no day is touched, and sync goes on.
    /// </summary>
    private void CompareClock(DateTimeOffset? sentAt)
    {
        var isBehind = sentAt - _time.GetUtcNow() > MaxClockLag;
        if (isBehind == _isClockBehind)
        {
            return;
        }

        _isClockBehind = isBehind;
        // Closed is for this time only: once the clock was right, a clock that is behind again is said again.
        _hasClosedClockBehind = false;
        NoticeChanged();
    }

    /// <summary>Sends one request with an access token for this account, and with a new one when the server does not accept it.</summary>
    private Task<T> Ask<T>(string accountId, Func<string, Task<T>> send, CancellationToken cancel) => Waiting(async () =>
    {
        var access = await GetAccess(cancel);
        try
        {
            return await Send();
        }
        catch (SyncUnauthorizedException)
        {
            access = await GetAccess(cancel, access.Token);
        }

        try
        {
            return await Send();
        }
        catch (SyncUnauthorizedException e)
        {
            throw new SyncUnreachableException(isOffline: false, e);
        }

        // Somebody else may have signed in since this sync began.
        Task<T> Send() => access.AccountId == accountId ? send(access.Token) : throw new SyncUnreachableException(isOffline: false);
    });

    private async Task<Access> GetAccess(CancellationToken cancel, string? refused = null)
    {
        // A refresh that has begun is never cut off, because the server ends a sign-in whose refresh token comes twice.
        var access = await _account.GetAccess(refused);
        cancel.ThrowIfCancellationRequested();
        return access ?? throw new SyncUnreachableException(_account.IsOffline);
    }

    /// <summary>Shows that the server is waking while an answer takes long.</summary>
    private async Task<T> Waiting<T>(Func<Task<T>> ask)
    {
        var isWaiting = true;
        using var timer = _time.CreateTimer(_ => Dispatcher.UIThread.Post(() =>
        {
            if (isWaiting && Status == SyncStatus.Syncing)
            {
                Status = SyncStatus.WakingServer;
            }
        }), null, WakingAfter, Timeout.InfiniteTimeSpan);
        try
        {
            return await ask();
        }
        finally
        {
            isWaiting = false;
            if (Status == SyncStatus.WakingServer)
            {
                Status = SyncStatus.Syncing;
            }
        }
    }

    private void SetDue(TimeSpan wait)
    {
        _due = _time.GetUtcNow() + wait;
        SetTimer();
    }

    private void SetTimer()
    {
        var wait = _due is { } due && due - _time.GetUtcNow() < Beat ? due - _time.GetUtcNow() : Beat;
        _timer?.Change(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    private void SetTrouble(SyncStatus? trouble)
    {
        if (trouble != _closedTrouble)
        {
            _closedTrouble = null;
        }

        _trouble = trouble;
        NoticeChanged();
    }

    private void StatusChanged()
    {
        Changed(nameof(StatusText));
        Changed(nameof(Detail));
    }

    private void NoticeChanged()
    {
        Changed(nameof(Notice));
        Changed(nameof(HasNotice));
        Changed(nameof(IsNews));
        Changed(nameof(IsAskingWhoseList));
        Changed(nameof(CanCloseNotice));
        Changed(nameof(UseThisListText));
    }

    private string? Explain(SyncStatus status) => status switch
    {
        SyncStatus.OtherAccount =>
            $"The list on this computer belongs to {(_list?.Email is not { } owner || owner == _account.Email ? "another account" : owner)}, and you are signed in as {Me}. "
            + "Roma keeps the two apart and syncs nothing until you decide.",
        SyncStatus.WrongClock =>
            "This computer's clock is ahead, so your changes cannot be synced. Correct the date and time in the system settings, and Roma sends them.",
        SyncStatus.NotAllowed => $"{Me} can no longer sync with this server. Your list is still on this computer.",
        SyncStatus.AppTooOld => "The server has something that this version of Roma does not know. Update Roma to go on syncing. Your list is still on this computer.",
        SyncStatus.Problem => "Some changes could not be synced. They are kept on this computer.",
        _ => null,
    };

    private string LastSyncedText() => LastSynced is null ? "" : $" Last synced {Ago()}.";

    private string Ago()
    {
        var ago = LastSynced is { } last ? _time.GetUtcNow() - last : TimeSpan.Zero;
        return ago switch
        {
            { TotalMinutes: < 1 } => "just now",
            { TotalHours: < 1 } => string.Create(CultureInfo.CurrentCulture, $"{(int)ago.TotalMinutes} min ago"),
            { TotalHours: < 2 } => "1 hour ago",
            { TotalDays: < 1 } => string.Create(CultureInfo.CurrentCulture, $"{(int)ago.TotalHours} hours ago"),
            { TotalDays: < 2 } => "1 day ago",
            _ => string.Create(CultureInfo.CurrentCulture, $"{(int)ago.TotalDays} days ago"),
        };
    }

    private static bool IsLocalTrouble(Exception e) => e is DbException or DbUpdateException or IOException;

    private static void Log(string message) => Trace.TraceWarning($"Sync: {message}");

    // The server's message never quotes a value.
    private static void Log(SyncError error) => Log($"{error.Error}: {error.Message} {error.Table} {error.Id} {error.Field}".TrimEnd());
}
