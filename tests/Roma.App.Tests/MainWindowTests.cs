using Avalonia.Headless.XUnit;
using Xunit;

namespace Roma.App.Tests;

public class MainWindowTests
{
    [AvaloniaFact]
    public void Main_window_opens_with_the_Roma_title()
    {
        var window = new MainWindow();
        window.Show();

        Assert.Equal("Roma", window.Title);
        Assert.True(window.IsVisible);
        Assert.Null(window.Content);
    }
}
