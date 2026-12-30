using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Roma.Desktop;

/// <summary>
/// On Linux, loads the text library that ships with the app (libHarfBuzzSharp.so, which lays out text) before
/// anything else runs. Windows and macOS do nothing here.
/// <para>
/// HarfBuzzSharp 8.3.1.3, which Avalonia 12.2.2 brings, reaches 59 of its own functions through a table that another
/// loaded copy of HarfBuzz can take over. When the computer's font list is out of date, for example right after a
/// font was installed, reading the fonts again loads the system's libharfbuzz (FreeType 2.14 or newer does that).
/// Calls meant for the app's copy then land in the system's copy, and the app ends at launch, before its window
/// shows, with "free(): invalid pointer".
/// </para>
/// <para>
/// Loading the app's copy here with every call bound at once (RTLD_NOW), while it is the only copy in the process,
/// keeps those calls in the app's copy. The runtime's own later load of the same file changes nothing about that.
/// Needed until Avalonia brings HarfBuzzSharp 14.4.0.100 or newer (14.4.0 to 14.4.0.4 do not have the fix); no
/// Avalonia version up to 12.2.2 does: https://github.com/dotnet/SkiaSharp/pull/5352
/// </para>
/// </summary>
internal static class OwnTextLibrary
{
    private const string FileName = "libHarfBuzzSharp.so";
    private const int BindEveryCallNow = 2; // RTLD_NOW

    /// <summary>
    /// The file that was loaded, or null when nothing was: not Linux, file not found, or it did not load. The app
    /// then starts as it did before, and a trace line says why.
    /// </summary>
    public static string? LoadFirst() => LoadFirst(Folders());

    internal static string? LoadFirst(IEnumerable<string> folders)
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        try
        {
            var file = folders.Select(folder => Path.Combine(folder, FileName)).FirstOrDefault(File.Exists);
            if (file is not null && dlopen(file, BindEveryCallNow) != 0)
            {
                return file;
            }

            Trace.WriteLine($"Roma did not load {FileName} first: {file ?? "not found"}.");
        }
        catch (Exception problem)
        {
            // For example a C library that has no dlopen under this name. Never a reason not to start.
            Trace.WriteLine($"Roma did not load {FileName} first: {problem.Message}");
        }

        return null;
    }

    /// <summary>
    /// The folders the runtime itself searches first for a native file, in its order, so that both load the same one.
    /// They are the folders of the native files the app was built with: the app's own folder when it is published,
    /// runtimes/linux-x64/native and the like in a build output.
    /// </summary>
    private static IEnumerable<string> Folders() =>
        ((AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string) ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

    // dlopen is in the C library itself since glibc 2.34, which every Linux with FreeType 2.14 has.
    [DllImport("libc.so.6")]
    private static extern nint dlopen(string file, int flags);
}
