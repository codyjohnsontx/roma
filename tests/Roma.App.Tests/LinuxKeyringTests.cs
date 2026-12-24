using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Roma.App.SignIn;
using Xunit;

namespace Roma.App.Tests;

/// <summary>
/// The real store on a real gnome-keyring. It runs on a D-Bus of its own, so the person's keyring is never touched, and
/// nothing on that bus can show an unlock prompt, which gnome-keyring takes as a dismissed one.
/// </summary>
public sealed class LinuxKeyringTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("roma-keyring-").FullName;
    private readonly List<Process> _running = [];

    private string BusAddress => $"unix:path={_folder}/bus";

    public void Dispose()
    {
        foreach (var process in Enumerable.Reverse(_running))
        {
            process.Kill();
            process.WaitForExit();
            process.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task A_sign_in_in_a_keyring_left_locked_is_trouble_and_not_a_missing_sign_in()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux has this keyring.");
        Assert.SkipUnless(
            new[] { "dbus-daemon", "dbus-send", "gnome-keyring-daemon" }.All(tool => File.Exists($"/usr/bin/{tool}")),
            "Needs dbus and gnome-keyring.");
        await StartKeyring();
        var store = new SystemTokenStore(_folder);

        Lock();
        Assert.Null(store.Read());

        Unlock();
        store.Write("the sign-in");
        Lock();
        Assert.Throws<TokenStoreException>(() => store.Read());
        Assert.Throws<TokenStoreException>(store.Clear);

        Unlock();
        Assert.Equal("the sign-in", store.Read());
        store.Clear();
        Assert.Null(store.Read());
    }

    private async Task StartKeyring()
    {
        var config = Path.Combine(_folder, "bus.conf");
        await File.WriteAllTextAsync(config, $"""
            <busconfig>
              <type>session</type>
              <listen>{BusAddress}</listen>
              <policy context="default">
                <allow send_destination="*" eavesdrop="true"/>
                <allow eavesdrop="true"/>
                <allow own="*"/>
              </policy>
            </busconfig>
            """, TestContext.Current.CancellationToken);
        var bus = Run("dbus-daemon", $"--config-file={config}", "--nofork", "--print-address");
        _running.Add(bus);
        Assert.NotNull(await bus.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken));

        // libsecret reads the process's own environment, which .NET's SetEnvironmentVariable leaves alone.
        Assert.Equal(0, setenv("DBUS_SESSION_BUS_ADDRESS", BusAddress, 1));
        // GLib would otherwise end the test run together with the bus.
        var connection = g_bus_get_sync(2, 0, out _);
        Assert.NotEqual(0, connection);
        g_dbus_connection_set_exit_on_close(connection, 0);

        var keyring = Run("gnome-keyring-daemon", "--foreground", "--unlock", "--components=secrets", $"--control-directory={_folder}/control");
        _running.Add(keyring);
        keyring.StandardInput.Write("password");
        keyring.StandardInput.Close();
        for (var i = 0; !Call("org.freedesktop.DBus", "/", "org.freedesktop.DBus.GetNameOwner", "string:org.freedesktop.secrets"); i++)
        {
            Assert.True(i < 100, "gnome-keyring did not start.");
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }

    private void Lock() => Assert.True(Call("org.freedesktop.secrets", "/org/freedesktop/secrets",
        "org.freedesktop.Secret.Service.Lock", "array:objpath:/org/freedesktop/secrets/collection/login"));

    /// <summary>Gives gnome-keyring the password the way its PAM module does at login, because its --unlock leaves a running one locked.</summary>
    private void Unlock()
    {
        using var control = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        control.Connect(new UnixDomainSocketEndPoint($"{_folder}/control/control"));
        // One byte to show who asks, then the whole length, the unlock command (1), and the password's length and text.
        control.Send([0]);
        control.Send([0, 0, 0, 20, 0, 0, 0, 1, 0, 0, 0, 8, .. "password"u8]);
        var answer = new byte[8];
        using var stream = new NetworkStream(control);
        stream.ReadExactly(answer);
        Assert.Equal([0, 0, 0, 8, 0, 0, 0, 0], answer);
    }

    private bool Call(string service, string path, string method, string argument)
    {
        using var call = Run("dbus-send", $"--bus={BusAddress}", "--print-reply", $"--dest={service}", path, method, argument);
        call.WaitForExit();
        return call.ExitCode == 0;
    }

    private Process Run(string tool, params string[] arguments)
    {
        var start = new ProcessStartInfo($"/usr/bin/{tool}", arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["DBUS_SESSION_BUS_ADDRESS"] = BusAddress;
        start.Environment["HOME"] = _folder;
        start.Environment["XDG_DATA_HOME"] = _folder;
        start.Environment["XDG_RUNTIME_DIR"] = _folder;
        start.Environment.Remove("GNOME_KEYRING_CONTROL");
        start.Environment.Remove("DISPLAY");
        start.Environment.Remove("WAYLAND_DISPLAY");
        return Process.Start(start)!;
    }

    [DllImport("libc", CharSet = CharSet.Ansi)]
    private static extern int setenv(string name, string value, int overwrite);

    [DllImport("libgio-2.0.so.0")]
    private static extern nint g_bus_get_sync(int type, nint cancellable, out nint error);

    [DllImport("libgio-2.0.so.0")]
    private static extern void g_dbus_connection_set_exit_on_close(nint connection, int exit);
}
