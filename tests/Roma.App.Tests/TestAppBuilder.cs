using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Roma.App.Tests.TestAppBuilder))]

namespace Roma.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
