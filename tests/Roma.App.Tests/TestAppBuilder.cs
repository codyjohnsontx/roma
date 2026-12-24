using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Roma.App.Tests.TestAppBuilder))]

namespace Roma.App.Tests;

public static class TestAppBuilder
{
    // Skia and the app's own font, not the headless stand-ins, so layout and screenshots match the real app.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
}
