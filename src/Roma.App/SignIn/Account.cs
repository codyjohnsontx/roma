using System.Buffers.Text;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Roma.App.Days;
using Roma.App.Sync;

namespace Roma.App.SignIn;

public enum AccountState
{
    SignedOut,
    SigningIn,
    SignedIn,
}

/// <summary>A token for one request, and the account it is for.</summary>
public sealed record Access(string Token, string AccountId)
{
    // Without this a record prints every value, and tokens must never reach a log.
    public override string ToString() => nameof(Access);
}

/// <summary>
/// The person's sign-in on this computer, and what the account menu shows. Roma works the same without one.
/// The refresh token is only ever in the <see cref="ITokenStore"/>, which every copy of Roma on this computer shares.
/// </summary>
public sealed class Account(SignInServer server, ITokenStore store, TimeProvider time, Func<Uri, Task<bool>> openBrowser) : ObservableObject
{
    /// <summary>How long the browser may take. The server keeps a sign-in open about as long.</summary>
    public static readonly TimeSpan SignInLimit = TimeSpan.FromMinutes(5);

    // Longer than the other copy's refresh can take.
    private static readonly TimeSpan LockLimit = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LockRetry = TimeSpan.FromMilliseconds(100);
    // A sign-out waits this many times at most, so that it still feels immediate.
    private const int SignOutLockTries = 5;

    // An access token this close to its end could run out on its way to the server.
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromMinutes(1);

    private const string MayBeLeft =
        "You are signed out. Roma could not check this computer's password storage (keyring). If an earlier sign-in is still there, the next start will use it, and you can sign out then.";

    private readonly SemaphoreSlim _oneRefresh = new(1);
    private readonly Lock _storeUse = new();
    private readonly ITokenStore _systemStore = store;
    // The one in use: the system's, or one in memory once that has failed.
    private ITokenStore _store = store;
    private int _signOuts;
    // From the start of a sign-out until the person counts as signed out or is told that they still are not.
    private volatile bool _isSigningOut;
    private CancellationTokenSource? _signIn;
    private string? _accessToken;
    private DateTimeOffset _accessTokenEnd;
    private AccountState _state;
    private string? _email;
    private string? _message;
    private string? _progress;
    private string? _storeNote;
    private bool _canTryAgain;

    public AccountState State
    {
        get => _state;
        private set
        {
            _isSigningOut = false;
            Set(ref _state, value);
            Changed(nameof(IsSignedOut));
            Changed(nameof(IsSigningIn));
            Changed(nameof(IsSignedIn));
            Changed(nameof(HasNotice));
            Changed(nameof(MenuName));
        }
    }

    public bool IsSignedOut => State == AccountState.SignedOut;
    public bool IsSigningIn => State == AccountState.SigningIn;
    public bool IsSignedIn => State == AccountState.SignedIn;

    /// <summary>The Google email, as the server gave it. Null if it gave none.</summary>
    public string? Email
    {
        get => _email;
        private set
        {
            Set(ref _email, value);
            Changed(nameof(MenuName));
        }
    }

    /// <summary>The server's fixed id for the account, or null while nobody is signed in or it is not known.</summary>
    public string? AccountId { get; private set; }

    /// <summary>Whether the last <see cref="GetAccessToken"/> that failed could not reach the server at all.</summary>
    internal bool IsOffline { get; private set; }

    /// <summary>What syncs the list with this account, or null when nothing does.</summary>
    public Syncer? Sync { get; internal set; }

    internal SignInServer Server => server;

    /// <summary>What went wrong last, or null.</summary>
    public string? Message
    {
        get => _message;
        private set
        {
            Set(ref _message, value);
            Changed(nameof(HasNotice));
        }
    }

    /// <summary>While signed in: whether <see cref="Message"/> is about trouble that asking the server again can solve.</summary>
    public bool CanTryAgain
    {
        get => _canTryAgain;
        private set => Set(ref _canTryAgain, value);
    }

    /// <summary>What a sign-in is waiting for.</summary>
    public string? Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    /// <summary>Set when this computer cannot keep the sign-in.</summary>
    public string? StoreNote
    {
        get => _storeNote;
        private set => Set(ref _storeNote, value);
    }

    /// <summary>
    /// True when the day list shows a notice: while signing in, and when a sign-in failed or ended.
    /// Trouble while signed in is only in the menu, because the list works the same without the server.
    /// </summary>
    public bool HasNotice => IsSigningIn || (IsSignedOut && Message is not null);

    /// <summary>What a screen reader says for the menu's button.</summary>
    public string MenuName => State switch
    {
        AccountState.SignedIn => Email is null ? "Account, signed in" : $"Account, signed in as {Email}",
        AccountState.SigningIn => "Account, signing in",
        _ => "Account, not signed in",
    };

    /// <summary>Picks up the sign-in kept on this computer, if there is one: when the app starts, and after a new sign-in that did not work.</summary>
    public async Task Start()
    {
        var saved = await UseStore(() =>
        {
            try
            {
                return Read(_store);
            }
            catch (TokenStoreException)
            {
                // In the same step, because a sign-in may be waiting to be saved.
                _store = new MemoryTokenStore();
                return null;
            }
        });

        if (saved is not null && IsSignedOut)
        {
            AccountId = saved.AccountId;
            Email = saved.Email;
            State = AccountState.SignedIn;
            // Asking at each start also keeps the sign-in from running out, which it does after 14 unused days.
            // The sync that has just begun asks by itself.
            if (Sync is null)
            {
                await GetAccessToken();
            }
        }
    }

    /// <summary>Signs in through the system browser. Returns when that worked, failed, ran out of time or was cancelled.</summary>
    public async Task SignIn()
    {
        if (!IsSignedOut)
        {
            return;
        }

        using var cancel = _signIn = new CancellationTokenSource();
        Message = null;
        Progress = "Your browser is open. Finish signing in there.";
        State = AccountState.SigningIn;
        var isCancelledLate = false;
        try
        {
            using var listener = new LoopbackListener();
            var state = RandomText();
            var verifier = RandomText();
            var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            if (!await openBrowser(server.AuthorizeAddress(listener.Address, state, challenge)))
            {
                throw new SignInException("Roma could not open your browser.");
            }

            var code = await listener.WaitForCode(state, SignInLimit, time, cancel.Token);
            Progress = "Finishing the sign-in. The server can take a minute to wake up.";
            var tokens = await server.Exchange(code, verifier, listener.Address, cancel.Token);
            var tokenEnd = time.GetUtcNow() + tokens.Lifetime;
            var signIn = new SavedSignIn(server.Address, tokens.RefreshToken, tokens.Email, tokens.AccountId);
            await UseStore(() =>
            {
                if (_store == _systemStore)
                {
                    Write(signIn);
                }
                else
                {
                    KeepInMemory(signIn);
                }
            });
            // The save can wait for a keyring to be unlocked. Cancelled meanwhile, nobody counts as signed in, so nothing is synced.
            isCancelledLate = cancel.IsCancellationRequested;
            if (isCancelledLate)
            {
                End(null);
            }
            else
            {
                Use(tokens, signIn, tokenEnd);
                State = AccountState.SignedIn;
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            End(null);
        }
        catch (SignInException e)
        {
            End(e.Message);
        }
        catch (SocketException)
        {
            End("Roma could not listen for your browser's answer on this computer.");
        }
        finally
        {
            _signIn = null;
        }

        if (isCancelledLate)
        {
            await ClearSignIn();
        }
        else if (IsSignedOut)
        {
            await Start();
        }
    }

    public void CancelSignIn() => _signIn?.Cancel();

    public void DismissMessage() => Message = null;

    /// <summary>
    /// An access token that is good for at least a minute, from a refresh if needed. Null if nobody is signed in or
    /// the server could not be asked, and then <see cref="Message"/> says why.
    /// </summary>
    public async Task<string?> GetAccessToken()
    {
        await _oneRefresh.WaitAsync();
        var signOuts = _signOuts;
        try
        {
            // A new token must not be saved behind a sign-out that is still telling the server.
            if (!IsSignedIn || _isSigningOut)
            {
                return null;
            }

            if (_accessToken is not null && time.GetUtcNow() < _accessTokenEnd - ExpiryMargin)
            {
                return _accessToken;
            }

            return await Refresh(signOuts);
        }
        catch (SignInException e)
        {
            if (IsSignedIn && _signOuts == signOuts)
            {
                IsOffline = e.InnerException is HttpRequestException;
                Message = $"{e.Message} Your list still works on this computer.";
                CanTryAgain = true;
            }

            return null;
        }
        finally
        {
            _oneRefresh.Release();
        }
    }

    /// <summary>
    /// <see cref="GetAccessToken"/> with the account the token is for. Null also when the person signed out while it was fetched.
    /// </summary>
    /// <param name="refused">A token that the server no longer accepts, so that it is not given again.</param>
    public async Task<Access?> GetAccess(string? refused = null)
    {
        if (refused is not null && refused == _accessToken)
        {
            _accessToken = null;
        }

        return await GetAccessToken() is { } token && token == _accessToken && AccountId is { } id ? new Access(token, id) : null;
    }

    /// <summary>Signs out on this computer at once, then tells the server.</summary>
    public async Task SignOut()
    {
        if (IsSignedIn)
        {
            await ClearSignIn();
        }
    }

    /// <summary>Takes the saved sign-in off this computer, which signs out, then tells the server.</summary>
    private async Task ClearSignIn()
    {
        SavedSignIn? saved = null;
        SavedSignIn? left = null;
        var isCleared = true;
        var isSystemStoreClean = true;
        var signOut = 0;
        var isRead = true;
        var otherCopies = await LockOutOtherCopies();
        try
        {
            // One step, so that a refresh which is ending cannot put a newer token in between.
            await UseStore(() =>
            {
                using var held = otherCopies;
                _isSigningOut = true;
                signOut = ++_signOuts;
                try
                {
                    saved = Read(_store);
                }
                catch (TokenStoreException)
                {
                    // It may still be possible to clear it.
                    isRead = false;
                }

                _store.Clear();
                if (_store != _systemStore)
                {
                    isSystemStoreClean = TryClearSystemStore(out left);
                }
            });
            if (IsSignedIn)
            {
                End(null);
            }
        }
        catch (TokenStoreException)
        {
            isCleared = false;
        }

        var isRevoked = saved is not null && await TryRevoke(saved.RefreshToken);
        var isLeftRevoked = left is not null && await TryRevoke(left.RefreshToken);
        if (!isCleared)
        {
            if (_signOuts != signOut)
            {
                return;
            }

            if (!IsSignedIn)
            {
                // Left by a sign-in that was cancelled while it was being saved.
                if (IsSignedOut && Message is null && !isRevoked)
                {
                    Message = MayBeLeft;
                }
            }
            else if (isRevoked)
            {
                // What is left in the store opens nothing any more.
                End(null);
            }
            else
            {
                Message = "Roma could not remove the sign-in from this computer's password storage (keyring), so you are still signed in. Press Sign out to try once more.";
                CanTryAgain = false;
                _isSigningOut = false;
            }
        }
        else if (!IsSignedOut || Message is not null)
        {
            // What the person did since then has its own message.
        }
        else if (!isSystemStoreClean && !isLeftRevoked)
        {
            Message = MayBeLeft;
        }
        else if (!isRead || (saved is not null && !isRevoked) || (left is not null && !isLeftRevoked))
        {
            Message = "You are signed out on this computer. Roma could not tell the server, which ends this sign-in by itself within 14 days.";
        }
    }

    private async Task<string?> Refresh(int signOuts)
    {
        using var held = await LockStore();
        // Another copy of Roma may have refreshed, signed out or signed in again since this one last looked.
        var isSignedOutHere = false;
        if (await UseStore(() => (isSignedOutHere = _signOuts != signOuts) ? null : Read(_store)) is not { } saved)
        {
            if (!isSignedOutHere)
            {
                End(null);
            }

            return null;
        }

        Tokens tokens;
        try
        {
            tokens = await server.Refresh(saved.RefreshToken);
        }
        catch (SignInRefusedException)
        {
            try
            {
                if (!await UseStore(() => Replace(saved, null, signOuts)))
                {
                    await EndIfSignedOutElsewhere(signOuts);
                    return null;
                }
            }
            catch (TokenStoreException)
            {
                // The token that stays behind is refused again at the next start.
            }

            End("Your sign-in has ended. Sign in again to use your account. Your list is still on this computer.");
            return null;
        }

        var tokenEnd = time.GetUtcNow() + tokens.Lifetime;
        var next = new SavedSignIn(server.Address, tokens.RefreshToken, tokens.Email ?? saved.Email, tokens.AccountId ?? saved.AccountId);
        if (!await UseStore(() => Replace(saved, next, signOuts)))
        {
            await EndIfSignedOutElsewhere(signOuts);
            // Signed out while the server was answering, so the new token must not outlive that.
            await TryRevoke(tokens.RefreshToken);
            return null;
        }

        Use(tokens, next, tokenEnd);
        return tokens.AccessToken;
    }

    /// <summary>Signs out here too when another copy of Roma has signed out, which leaves the store empty.</summary>
    private async Task EndIfSignedOutElsewhere(int signOuts)
    {
        try
        {
            if (await UseStore(() => _signOuts == signOuts && Read(_store) is null))
            {
                End(null);
            }
        }
        catch (TokenStoreException)
        {
            // The next refresh looks again.
        }
    }

    /// <summary>
    /// Keeps a refresh in another copy of Roma from saving its new token over a sign-out. Null when the lock cannot be
    /// had soon: a refresh that is still waiting for the server then finds the store empty and drops its token.
    /// </summary>
    private async Task<IDisposable?> LockOutOtherCopies()
    {
        try
        {
            for (var i = 0; i < SignOutLockTries; i++)
            {
                if (_systemStore.TryLock() is { } held)
                {
                    return held;
                }

                await Task.Delay(LockRetry);
            }
        }
        catch (TokenStoreException)
        {
            // Signing out must also work without the lock.
        }

        return null;
    }

    private async Task<IDisposable> LockStore()
    {
        var start = time.GetTimestamp();
        while (true)
        {
            if (_store.TryLock() is { } held)
            {
                return held;
            }

            if (time.GetElapsedTime(start) > LockLimit)
            {
                throw new SignInException("Another copy of Roma is busy with your sign-in.");
            }

            await Task.Delay(LockRetry);
        }
    }

    private async Task<bool> TryRevoke(string refreshToken)
    {
        try
        {
            await server.Revoke(refreshToken);
            return true;
        }
        catch (SignInException)
        {
            return false;
        }
    }

    /// <param name="tokenEnd">Counted from the server's reply, because saving can wait for a keyring to be unlocked.</param>
    private void Use(Tokens tokens, SavedSignIn saved, DateTimeOffset tokenEnd)
    {
        _accessToken = tokens.AccessToken;
        _accessTokenEnd = tokenEnd;
        AccountId = saved.AccountId;
        Email = saved.Email;
        Message = null;
    }

    private void End(string? message)
    {
        _accessToken = null;
        AccountId = null;
        Email = null;
        Message = message;
        State = AccountState.SignedOut;
    }

    private static string RandomText() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Uses the store away from the screen's thread, one use at a time.</summary>
    private async Task<T> UseStore<T>(Func<T> use)
    {
        try
        {
            return await Task.Run(() =>
            {
                lock (_storeUse)
                {
                    return use();
                }
            });
        }
        finally
        {
            StoreNote = _store is MemoryTokenStore
                ? "Roma cannot use this computer's password storage (keyring), so you stay signed in only until you close Roma."
                : null;
        }
    }

    private Task UseStore(Action use) => UseStore(() =>
    {
        use();
        return true;
    });

    // The methods below run inside UseStore.

    private SavedSignIn? Read(ITokenStore from)
    {
        try
        {
            // A token is only for the server that gave it.
            return from.Read() is { } text && JsonSerializer.Deserialize<SavedSignIn>(text) is { } saved && saved.Server == server.Address ? saved : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void Write(SavedSignIn signIn)
    {
        try
        {
            _store.Write(JsonSerializer.Serialize(signIn));
        }
        catch (TokenStoreException)
        {
            KeepInMemory(signIn);
        }
    }

    private void KeepInMemory(SavedSignIn signIn)
    {
        // A token that is still in there has been used or is from an earlier sign-in, and the server ends a sign-in
        // whose token comes twice. If it cannot be cleared now, signing out tries again.
        TryClearSystemStore(out _);
        _store = new MemoryTokenStore();
        _store.Write(JsonSerializer.Serialize(signIn));
    }

    /// <summary>False if a sign-in may still be in the system's store. <paramref name="held"/> is what could be read there.</summary>
    private bool TryClearSystemStore(out SavedSignIn? held)
    {
        held = null;
        var isClean = false;
        try
        {
            held = Read(_systemStore);
            isClean = held is null;
        }
        catch (TokenStoreException)
        {
            // It may still be possible to clear it.
        }

        try
        {
            _systemStore.Clear();
            return true;
        }
        catch (TokenStoreException)
        {
            return isClean;
        }
    }

    /// <summary>
    /// Puts <paramref name="next"/> in the place of <paramref name="expected"/>. False if that is no longer there or
    /// the person has signed out since there were <paramref name="signOuts"/>.
    /// </summary>
    private bool Replace(SavedSignIn expected, SavedSignIn? next, int signOuts)
    {
        if (_signOuts != signOuts)
        {
            return false;
        }

        try
        {
            if (Read(_store) != expected)
            {
                return false;
            }
        }
        catch (TokenStoreException) when (next is not null)
        {
            // The old token has been used, so dropping the new one would end the sign-in.
            KeepInMemory(next);
            return true;
        }

        if (next is null)
        {
            _store.Clear();
        }
        else
        {
            Write(next);
        }

        return true;
    }

    private sealed record SavedSignIn(Uri Server, string RefreshToken, string? Email, string? AccountId = null)
    {
        // Without this a record prints every value, and tokens must never reach a log.
        public override string ToString() => nameof(SavedSignIn);
    }
}
