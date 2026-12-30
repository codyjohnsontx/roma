using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Roma.App.SignIn;

/// <summary>The account button in the day list's header and the menu it opens.</summary>
public partial class AccountMenu : UserControl
{
    private Account? _account;

    public AccountMenu()
    {
        InitializeComponent();
        TryAgain.PropertyChanged += (_, e) =>
        {
            // The button goes once a try has worked, also while the keyboard is on it.
            if (e.Property == IsVisibleProperty && !TryAgain.IsVisible && Open.Flyout!.IsOpen)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (Open.Flyout.IsOpen && !Menu.IsKeyboardFocusWithin)
                    {
                        SignOut.Focus(MainView.FocusMethod(this));
                    }
                });
            }
        };
    }

    /// <summary>Puts the keyboard focus on the button.</summary>
    public void FocusButton() => Open.Focus(NavigationMethod.Directional);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _account?.PropertyChanged -= OnAccountChanged;
        _account = DataContext as Account;
        _account?.PropertyChanged += OnAccountChanged;
    }

    private void OnAccountChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The sign-in ended while the menu showed it.
        if (e.PropertyName == nameof(Account.State) && _account!.IsSignedOut)
        {
            Open.Flyout!.Hide();
        }
    }

    // Right after this the menu focuses its first button by itself, without the ring that shows a keyboard user where
    // they are. A button that already has the focus keeps it as it is, so this comes first and not later.
    private void OnOpened(object? sender, EventArgs e) =>
        (_account!.IsSignedOut ? SignIn : _account.Sync is { CanTryAgain: true } ? TryAgain : SignOut).Focus(MainView.FocusMethod(this));

    // The notice below the list takes over from here, so the menu gets out of the way.
    private async void OnSignIn(object? sender, RoutedEventArgs e)
    {
        Open.Flyout!.Hide();
        await _account!.SignIn();
    }

    private async void OnTryAgain(object? sender, RoutedEventArgs e) => await (_account!.Sync?.TryAgain() ?? Task.CompletedTask);

    private async void OnSignOut(object? sender, RoutedEventArgs e) => await _account!.SignOut();
}
