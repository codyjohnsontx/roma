using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Roma.App.Timers;

/// <summary>The timer bar. It only sends its two buttons to the view model.</summary>
public partial class TimerBarView : UserControl
{
    public TimerBarView()
    {
        InitializeComponent();
    }

    private void OnPauseOrResume(object? sender, RoutedEventArgs e) => (DataContext as TimerBarViewModel)?.PauseOrResume();

    private void OnStop(object? sender, RoutedEventArgs e) => (DataContext as TimerBarViewModel)?.Stop();
}
