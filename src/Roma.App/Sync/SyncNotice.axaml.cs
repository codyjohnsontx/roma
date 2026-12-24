using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Roma.App.SignIn;

namespace Roma.App.Sync;

/// <summary>The box under the day list's header for what the person should know or decide about sync.</summary>
public partial class SyncNotice : UserControl
{
    private Syncer? _sync;

    public SyncNotice()
    {
        InitializeComponent();
    }

    /// <summary>Gets the keyboard focus when the notice goes away while it had it.</summary>
    public AccountMenu? Menu { get; set; }

    /// <summary>Signs out. Only the account can do that.</summary>
    public Func<Task>? SignOut { get; set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _sync?.PropertyChanged -= OnSyncChanged;
        _sync = DataContext as Syncer;
        _sync?.PropertyChanged += OnSyncChanged;
    }

    private void OnSyncChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Syncer.HasNotice) && !_sync!.HasNotice && IsKeyboardFocusWithin)
        {
            Dispatcher.UIThread.Post(() => Menu?.FocusButton(), DispatcherPriority.Background);
        }
    }

    private async void OnSignOut(object? sender, RoutedEventArgs e) => await (SignOut?.Invoke() ?? Task.CompletedTask);

    private async void OnUseThisList(object? sender, RoutedEventArgs e) => await _sync!.UseThisList();

    private void OnClose(object? sender, RoutedEventArgs e) => _sync!.CloseNotice();
}
