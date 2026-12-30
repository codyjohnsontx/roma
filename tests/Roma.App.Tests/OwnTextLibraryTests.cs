using System.Diagnostics;
using Roma.Desktop;
using Xunit;

namespace Roma.App.Tests;

/// <summary>
/// What the Linux and Windows app does first at its start. These tests run it in the test program, whose build output
/// holds the text library in the same place as the app's.
/// </summary>
public sealed class OwnTextLibraryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("roma-app-tests-").FullName;
    private readonly Lines _traced = new();

    public OwnTextLibraryTests() => Trace.Listeners.Add(_traced);

    public void Dispose()
    {
        Trace.Listeners.Remove(_traced);
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>One trace line on Linux, which says what was not loaded, and none on Windows and macOS.</summary>
    private void AssertTracedOnlyOnLinux(string expected)
    {
        var lines = _traced.About("libHarfBuzzSharp.so");
        if (OperatingSystem.IsLinux())
        {
            Assert.Contains(expected, Assert.Single(lines));
        }
        else
        {
            Assert.Empty(lines);
        }
    }

    [Fact]
    public void Linux_loads_the_text_library_of_the_build_output_and_Windows_and_macOS_load_nothing()
    {
        var loaded = OwnTextLibrary.LoadFirst();

        if (!OperatingSystem.IsLinux())
        {
            Assert.Null(loaded);
            return;
        }

        Assert.NotNull(loaded);
        Assert.Equal("libHarfBuzzSharp.so", Path.GetFileName(loaded));
        Assert.StartsWith(AppContext.BaseDirectory, loaded);
        Assert.True(File.Exists(loaded));
        Assert.Empty(_traced.About("libHarfBuzzSharp.so"));
    }

    [Fact]
    public void The_file_is_looked_for_where_the_runtime_itself_looks_for_it()
    {
        // The app's own folder comes first: a published app keeps the library there, and the runtime tries it first too.
        Assert.Equal(AppContext.BaseDirectory, OwnTextLibrary.Folders().First());
    }

    [Fact]
    public void A_missing_file_loads_nothing_and_stops_nothing()
    {
        Assert.Null(OwnTextLibrary.LoadFirst([_folder, Path.Combine(_folder, "not there")]));

        AssertTracedOnlyOnLinux("not found");
    }

    [Fact]
    public void A_file_that_is_no_library_loads_nothing_and_stops_nothing()
    {
        var file = Path.Combine(_folder, "libHarfBuzzSharp.so");
        File.WriteAllText(file, "This is not a library.");

        Assert.Null(OwnTextLibrary.LoadFirst([_folder]));

        AssertTracedOnlyOnLinux(file);
    }

    [Fact]
    public void The_first_folder_that_holds_the_file_is_taken()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux loads it.");
        var real = OwnTextLibrary.LoadFirst();
        Assert.NotNull(real);

        Assert.Equal(real, OwnTextLibrary.LoadFirst([_folder, Path.GetDirectoryName(real)!, AppContext.BaseDirectory]));
    }

    private sealed class Lines : TraceListener
    {
        private readonly List<string> _lines = [];

        public string[] About(string word)
        {
            lock (_lines)
            {
                return [.. _lines.Where(line => line.Contains(word))];
            }
        }

        public override void Write(string? message) => WriteLine(message);

        public override void WriteLine(string? message)
        {
            lock (_lines)
            {
                _lines.Add(message ?? "");
            }
        }
    }
}
