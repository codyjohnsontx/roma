using Roma.App.SignIn;

namespace Roma.App.Tests;

/// <summary>Stands in for the system's keyring, which the tests never touch.</summary>
internal sealed class FakeTokenStore : ITokenStore
{
    private readonly SemaphoreSlim _lock = new(1);

    public string? Text { get; set; }
    public bool CannotRead { get; set; }
    public bool CannotWrite { get; set; }
    public bool CannotClear { get; set; }

    /// <summary>The texts written, oldest first.</summary>
    public List<string> Written { get; } = [];

    /// <summary>When set, reading waits for it, as for a person who has yet to unlock the keyring.</summary>
    public ManualResetEventSlim? HoldRead { get; set; }

    public string? Read()
    {
        HoldRead?.Wait();
        return CannotRead ? throw new TokenStoreException() : Text;
    }

    public void Write(string text)
    {
        if (CannotWrite)
        {
            throw new TokenStoreException();
        }

        Text = text;
        Written.Add(text);
    }

    public void Clear()
    {
        if (CannotClear)
        {
            throw new TokenStoreException();
        }

        Text = null;
    }

    public IDisposable? TryLock() => _lock.Wait(0) ? new Release(_lock) : null;

    private sealed class Release(SemaphoreSlim held) : IDisposable
    {
        public void Dispose() => held.Release();
    }
}
