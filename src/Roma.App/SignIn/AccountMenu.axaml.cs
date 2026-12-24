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

    private void OnOpened(object? sender, EventArgs e)
    {
        // The menu focuses its first button by itself, but without the ring that shows a keyboard user where they are.
        if (Open.Classes.Contains(":focus-visible"))
        {
            Dispatcher.UIThread.Post(() => (_account!.IsSignedOut ? SignIn : Message.IsEffectivelyVisible && _account.CanTryAgain ? TryAgain : SignOut).Focus(NavigationMethod.Tab));
        }
    }

    // The notice in the list takes over from here, so the menu gets out of the way.
    private async void OnSignIn(object? sender, RoutedEventArgs e)
    {
        Open.Flyout!.Hide();
        await _account!.SignIn();
    }

    private async void OnTryAgain(object? sender, RoutedEventArgs e)
    {
        await _account!.GetAccessToken();
        if (_account.IsSignedIn && _account.Message is null && Open.Flyout!.IsOpen)
        {
            // The button that was used is gone.
            SignOut.Focus(NavigationMethod.Directional);
        }
    }

    private async void OnSignOut(object? sender, RoutedEventArgs e) => await _account!.SignOut();
}
