using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Xunit;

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

    /// <summary>
    /// Checks that the picture has the size of the window and that text was really drawn in it:
    /// a line of text that is inside the window shows in its own colour on its background, with shades between at the edges of the letters.
    /// </summary>
    public static void AssertDrawn(Screen screen, WriteableBitmap frame)
    {
        Assert.Equal((int)screen.Window.ClientSize.Width, frame.PixelSize.Width);
        var window = new Rect(screen.Window.ClientSize);
        var (text, corner) = screen.Shown<TextBlock>()
            .Where(t => t.Bounds.Width >= 1 && t.Bounds.Height >= 1 && (t.Text?.Length > 0 || t.Inlines?.Count > 0))
            .Select(t => (Text: t, Corner: t.TranslatePoint(default, screen.Window)!.Value))
            .First(t => window.Contains(new Rect(t.Corner, t.Text.Bounds.Size)));
        var colours = new HashSet<int>();
        for (var y = 0; y < (int)text.Bounds.Height; y++)
        {
            for (var x = 0; x < (int)text.Bounds.Width; x++)
            {
                colours.Add(ColourAt(frame, (int)corner.X + x, (int)corner.Y + y));
            }
        }

        Assert.True(colours.Count > 2, "The text was not drawn.");
    }

    /// <summary>Draws the window, keeps the picture under <paramref name="name"/> and checks that <paramref name="text"/> was drawn in it.</summary>
    public static void AssertDrawn(Screen screen, TextBlock text, string name)
    {
        var frame = Capture(screen, name);

        Assert.Equal((int)screen.Window.ClientSize.Width, frame.PixelSize.Width);
        // Text is drawn in its own colour on the colour behind it, with shades between at the edges of the letters.
        var corner = text.TranslatePoint(default, screen.Window)!.Value;
        var colours = new HashSet<int>();
        for (var y = Math.Max(0, (int)corner.Y); y < Math.Min(frame.PixelSize.Height, (int)(corner.Y + text.Bounds.Height)); y++)
        {
            for (var x = Math.Max(0, (int)corner.X); x < Math.Min(frame.PixelSize.Width, (int)(corner.X + text.Bounds.Width)); x++)
            {
                colours.Add(ColourAt(frame, x, y));
            }
        }

        Assert.True(colours.Count > 2, $"\"{text.Text}\" was not drawn.");
    }

    /// <summary>The colour of one pixel as 0xRRGGBB.</summary>
    public static int ColourAt(WriteableBitmap frame, int x, int y)
    {
        // Reading outside the picture would read memory that is not its own.
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(x, frame.PixelSize.Width);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, frame.PixelSize.Height);
        using var pixels = frame.Lock();
        var pixel = Marshal.ReadInt32(pixels.Address, (y * pixels.RowBytes) + (x * 4));
        var (first, second, third) = ((pixel >> 16) & 0xFF, (pixel >> 8) & 0xFF, pixel & 0xFF);
        return pixels.Format == PixelFormats.Rgba8888 ? (third << 16) | (second << 8) | first : (first << 16) | (second << 8) | third;
    }
}
