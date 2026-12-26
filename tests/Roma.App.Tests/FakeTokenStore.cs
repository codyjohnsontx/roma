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

    /// <summary>When set, reading waits for it, as for a keyring that is slow to answer.</summary>
    public ManualResetEventSlim? HoldRead { get; set; }

    /// <summary>When set, writing waits for it, as for a keyring that has to be unlocked.</summary>
    public ManualResetEventSlim? HoldWrite { get; set; }

    /// <summary>A write waits for <see cref="HoldWrite"/>.</summary>
    public ManualResetEventSlim IsWriting { get; } = new();

    /// <summary>The texts written, oldest first.</summary>
    public List<string> Written { get; } = [];

    public string? Read()
    {
        HoldRead?.Wait();
        return CannotRead ? throw new TokenStoreException() : Text;
    }

    public void Write(string text)
    {
        if (HoldWrite is { } hold)
        {
            IsWriting.Set();
            hold.Wait();
        }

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
