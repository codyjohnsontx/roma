using System.Text;
using Microsoft.Identity.Client.Extensions.Msal;
using SystemStorage = Microsoft.Identity.Client.Extensions.Msal.Storage;

namespace Roma.App.SignIn;

/// <summary>Where the sign-in is kept between starts. The calls can wait for the person to unlock a keyring.</summary>
/// <remarks>Every call may throw a <see cref="TokenStoreException"/>.</remarks>
public interface ITokenStore
{
    string? Read();

    /// <summary>Returns only once the text can be read back.</summary>
    void Write(string text);

    /// <summary>Returns only once nothing can be read back.</summary>
    void Clear();

    /// <summary>Held around a refresh, so two copies of Roma never send the same refresh token, and while a sign-out clears the store. Null while another copy holds it.</summary>
    IDisposable? TryLock();
}

public sealed class TokenStoreException(Exception? inner = null)
    : SignInException("Roma could not use this computer's password storage (keyring).", inner);

/// <summary>
/// The system's own protected storage: the Keychain on a Mac, a file encrypted with DPAPI on Windows and
/// libsecret's keyring on Linux. There is no plain file to fall back to.
/// </summary>
public sealed class SystemTokenStore(string folder) : ITokenStore
{
    private SystemStorage? _storage;

    // On a Mac and Linux the library only touches the file, to mark the time of the last change.
    private SystemStorage Storage => _storage ??= SystemStorage.Create(
        new StorageCreationPropertiesBuilder("sign-in.bin", folder)
            .WithMacKeyChain("Roma", "sign-in")
            .WithLinuxKeyring("com.roma.desktop", MsalCacheHelper.LinuxKeyRingDefaultCollection, "Roma sign-in",
                LinuxKeyring.Application, LinuxKeyring.Kind)
            .Build());

    public string? Read() => Try<string?>(() =>
    {
        if (Storage.ReadData() is { Length: > 0 } data)
        {
            return Encoding.UTF8.GetString(data);
        }

        // The library reads a sign-in as missing when the person dismisses the prompt to unlock the keyring.
        return OperatingSystem.IsLinux() && LinuxKeyring.HasLockedSignIn() ? throw new TokenStoreException() : null;
    });

    public void Write(string text) => Try(() =>
    {
        Storage.WriteData(Encoding.UTF8.GetBytes(text));
        return Read() == text ? text : throw new TokenStoreException();
    });

    public void Clear() => Try<object?>(() =>
    {
        Storage.Clear();
        return Read() is null ? null : throw new TokenStoreException();
    });

    public IDisposable? TryLock()
    {
        try
        {
            Directory.CreateDirectory(folder);
            return new FileStream(Path.Combine(folder, "sign-in.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException e)
        {
            throw new TokenStoreException(e);
        }
    }

    private static T Try<T>(Func<T> use)
    {
        try
        {
            return use();
        }
        catch (Exception e) when (e is not TokenStoreException)
        {
            // A missing library, no keyring service, a keyring left locked: the library has a type for each system and case.
            throw new TokenStoreException(e);
        }
    }
}

/// <summary>Keeps the sign-in until Roma closes, for a computer without a keyring.</summary>
public sealed class MemoryTokenStore : ITokenStore
{
    private string? _text;

    public string? Read() => _text;

    public void Write(string text) => _text = text;

    public void Clear() => _text = null;

    public IDisposable? TryLock() => new MemoryStream();
}
