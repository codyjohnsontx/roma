using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Roma.App.DeviceTests;
using Xunit;

namespace Roma.App.Tests;

public class NotificationDeviceTestPanelTests
{
    [AvaloniaFact]
    public void Window_without_a_device_test_shows_no_panel()
    {
        var window = new MainWindow(null);
        window.Show();

        Assert.Null(window.Content);
    }

    [AvaloniaFact]
    public void Clicking_the_button_runs_the_test_and_shows_each_step()
    {
        var test = new FakeTest();
        var window = new MainWindow(test);
        window.Show();

        var panel = Assert.IsType<NotificationDeviceTestPanel>(window.Content);
        var button = panel.GetVisualDescendants().OfType<Button>().Single();
        Assert.Equal("Ask permission and notify in 10 s", button.Content);

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, test.Runs);
        var result = panel.GetVisualDescendants().OfType<SelectableTextBlock>().Single().Text;
        Assert.Contains("Run 1 started.", result);
        Assert.Contains("Permission: granted.", result);
        Assert.Contains("Notification accepted for delivery.", result);
        Assert.True(button.IsEnabled);
    }

    [AvaloniaFact]
    public void An_exception_from_the_test_is_shown_with_its_text()
    {
        var window = new MainWindow(new ThrowingTest());
        window.Show();

        var panel = Assert.IsType<NotificationDeviceTestPanel>(window.Content);
        var button = panel.GetVisualDescendants().OfType<Button>().Single();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        var result = panel.GetVisualDescendants().OfType<SelectableTextBlock>().Single().Text;
        Assert.Contains("Error: InvalidOperationException: center unavailable", result);
        Assert.True(button.IsEnabled);
    }

    [AvaloniaFact]
    public void A_second_run_keeps_the_first_run_and_its_late_reports_listed()
    {
        var test = new LateReportTest();
        var window = new MainWindow(test);
        window.Show();

        var panel = Assert.IsType<NotificationDeviceTestPanel>(window.Content);
        var button = panel.GetVisualDescendants().OfType<Button>().Single();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        test.FirstReport!("Delivered from run 1.");
        Dispatcher.UIThread.RunJobs();

        var lines = panel.GetVisualDescendants().OfType<SelectableTextBlock>().Single().Text!
            .Split(Environment.NewLine)
            .Select(line => line[10..])
            .ToArray();
        Assert.Equal(
            ["Run 1 started.", "Accepted.", "Run 2 started.", "Accepted.", "Delivered from run 1."],
            lines);
    }

    private sealed class LateReportTest : INotificationDeviceTest
    {
        public Action<string>? FirstReport { get; private set; }

        public Task RunAsync(Action<string> report)
        {
            FirstReport ??= report;
            report("Accepted.");
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTest : INotificationDeviceTest
    {
        public int Runs { get; private set; }

        public Task RunAsync(Action<string> report)
        {
            Runs++;
            report("Permission: granted.");
            report("Notification accepted for delivery.");
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingTest : INotificationDeviceTest
    {
        public Task RunAsync(Action<string> report) =>
            Task.FromException(new InvalidOperationException("center unavailable"));
    }
}
