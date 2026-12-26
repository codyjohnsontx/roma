using Roma.App.SignIn;
using Xunit;

namespace Roma.App.Tests;

/// <summary>The part of the real store that is a plain file. None of this reaches a keyring.</summary>
public sealed class TokenStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("roma-lock-").FullName;

    private string LockFile => Path.Combine(_folder, "sign-in.lock");

    public void Dispose()
    {
        if (File.Exists(LockFile))
        {
            File.SetAttributes(LockFile, FileAttributes.Normal);
        }

        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Only_one_copy_of_Roma_has_the_lock()
    {
        using (new SystemTokenStore(_folder).TryLock())
        {
            Assert.Null(new SystemTokenStore(_folder).TryLock());
        }

        using var held = new SystemTokenStore(_folder).TryLock();
        Assert.NotNull(held);
    }

    [Fact]
    public void A_lock_file_Roma_may_not_write_is_trouble_with_the_store()
    {
        Assert.SkipWhen(Environment.IsPrivilegedProcess && !OperatingSystem.IsWindows(), "An administrator may write every file here.");
        File.WriteAllText(LockFile, "");
        File.SetAttributes(LockFile, FileAttributes.ReadOnly);

        Assert.Throws<TokenStoreException>(() => new SystemTokenStore(_folder).TryLock());
    }
}
