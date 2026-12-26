using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Roma.App.SignIn;

/// <summary>
/// The box under the day list's header while a sign-in waits for the browser, or when one failed or ended.
/// It is part of the page, because a menu closes when the person goes to their browser.
/// </summary>
public partial class AccountNotice : UserControl
{
    private Account? _account;

    public AccountNotice()
    {
        InitializeComponent();
    }

    /// <summary>Gets the keyboard focus when the notice goes away while it had it.</summary>
    public AccountMenu? Menu { get; set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _account?.PropertyChanged -= OnAccountChanged;
        _account = DataContext as Account;
        _account?.PropertyChanged += OnAccountChanged;
    }

    private void OnAccountChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Signing in is always the person's own click, so the focus may follow it here.
        if (e.PropertyName == nameof(Account.State) && (_account!.IsSigningIn || IsKeyboardFocusWithin))
        {
            MoveFocus();
        }
    }

    /// <summary>Focuses the button that goes with what the notice shows, or the menu's button once the notice is gone.</summary>
    private void MoveFocus() =>
        // Later, because the button is not shown yet and a menu that closes first gives the focus back to its own button.
        Dispatcher.UIThread.Post(() =>
        {
            if (_account!.HasNotice)
            {
                (_account.IsSigningIn ? CancelSignIn : SignInAgain).Focus(NavigationMethod.Directional);
            }
            else
            {
                Menu?.FocusButton();
            }
        }, DispatcherPriority.Background);

    private async void OnSignIn(object? sender, RoutedEventArgs e) => await _account!.SignIn();

    private void OnCancel(object? sender, RoutedEventArgs e) => _account!.CancelSignIn();

    private void OnClose(object? sender, RoutedEventArgs e)
    {
        _account!.DismissMessage();
        MoveFocus();
    }
}
