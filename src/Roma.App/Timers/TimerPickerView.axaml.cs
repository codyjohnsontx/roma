using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Roma.App.Timers;

/// <summary>The timer picker. Enter in a field starts the timer and Escape closes the picker.</summary>
public partial class TimerPickerView : UserControl
{
    public TimerPickerView()
    {
        InitializeComponent();
    }

    private TimerPickerViewModel? Picker => DataContext as TimerPickerViewModel;

    /// <summary>
    /// Puts the keyboard in the length field with its number selected, so typing replaces it and Enter starts.
    /// </summary>
    public void FocusLength()
    {
        UpdateLayout();
        var length = Picker is { IsRounds: true } ? FocusMinutes : Minutes;
        length.Focus(NavigationMethod.Directional);
        length.SelectAll();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Picker?.Cancel();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && e.Source is TextBox)
        {
            Picker?.Start();
            e.Handled = true;
        }
    }

    private void OnStart(object? sender, RoutedEventArgs e) => Picker?.Start();

    private void OnCancel(object? sender, RoutedEventArgs e) => Picker?.Cancel();
}
