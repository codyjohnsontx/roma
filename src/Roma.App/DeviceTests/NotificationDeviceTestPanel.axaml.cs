using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Roma.App.DeviceTests;

/// <summary>Temporary panel for the Mac notification device test.</summary>
public partial class NotificationDeviceTestPanel : UserControl
{
    private readonly INotificationDeviceTest? _test;
    private readonly List<string> _lines = [];
    private int _runs;

    // Used by the XAML loader and the designer.
    public NotificationDeviceTestPanel()
    {
        InitializeComponent();
    }

    public NotificationDeviceTestPanel(INotificationDeviceTest test)
        : this()
    {
        _test = test;
    }

    private async void OnRunClick(object? sender, RoutedEventArgs e)
    {
        if (_test is null)
        {
            return;
        }

        RunButton.IsEnabled = false;
        // Earlier runs stay listed, so a late report (for example the
        // notification firing) still reads in order after its own run.
        _runs++;
        Report($"Run {_runs} started.");
        try
        {
            await _test.RunAsync(Report);
        }
        catch (Exception ex)
        {
            Report($"Error: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            RunButton.IsEnabled = true;
        }
    }

    private void Report(string line)
    {
        var stamped = $"{DateTime.Now:HH:mm:ss}  {line}";
        Dispatcher.UIThread.Post(() =>
        {
            _lines.Add(stamped);
            ResultText.Text = string.Join(Environment.NewLine, _lines);
        });
    }
}
