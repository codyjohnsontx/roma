using System.Runtime.InteropServices;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Roma.App.Tests;

/// <summary>
/// Pictures of the window as the app really draws it. Set ROMA_SCREENSHOTS to a folder to keep them;
/// without it they are only drawn, which still proves the screen renders.
/// </summary>
internal static class Screenshots
{
    private static readonly string? Folder = Environment.GetEnvironmentVariable("ROMA_SCREENSHOTS") is { Length: > 0 } folder ? folder : null;

    public static WriteableBitmap Capture(Screen screen, string? name = null)
    {
        screen.Settle();
        var frame = screen.Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("The window was not drawn.");
        if (Folder is not null && name is not null)
        {
            Directory.CreateDirectory(Folder);
            frame.Save(Path.Combine(Folder, name + ".png"), PngBitmapEncoderOptions.Default);
        }

        return frame;
    }

    /// <summary>The colour of one pixel as 0xRRGGBB.</summary>
    public static int ColourAt(WriteableBitmap frame, int x, int y)
    {
        using var pixels = frame.Lock();
        var pixel = Marshal.ReadInt32(pixels.Address, (y * pixels.RowBytes) + (x * 4));
        var (first, second, third) = ((pixel >> 16) & 0xFF, (pixel >> 8) & 0xFF, pixel & 0xFF);
        return pixels.Format == PixelFormats.Rgba8888 ? (third << 16) | (second << 8) | first : (first << 16) | (second << 8) | third;
    }
}
