using System.Windows;
using System.Windows.Controls;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App;

/// <summary>Anmeldung beim Start, sobald es Benutzerkonten gibt.</summary>
public static class LoginWindow
{
    /// <returns>Der angemeldete Benutzer oder null, wenn abgebrochen wurde.</returns>
    public static AppUser? Prompt(AuthService auth)
    {
        AppUser? result = null;
        var attempts = 0;
        var window = new Window
        {
            Title = "PEPOUT – Anmelden", Width = 400, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true,
        };
        window.SetResourceReference(Control.BackgroundProperty, "ApplicationBackgroundBrush");
        window.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");

        var name = new Wpf.Ui.Controls.TextBox { PlaceholderText = "Benutzername", Margin = new Thickness(0, 0, 0, 8) };
        var password = new Wpf.Ui.Controls.PasswordBox { PlaceholderText = "Passwort", Margin = new Thickness(0, 0, 0, 8) };
        var error = new TextBlock { Foreground = System.Windows.Media.Brushes.IndianRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        var ok = new Wpf.Ui.Controls.Button { Content = "Anmelden", Appearance = Wpf.Ui.Controls.ControlAppearance.Primary, IsDefault = true, MinWidth = 110, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Wpf.Ui.Controls.Button { Content = "Beenden", IsCancel = true, MinWidth = 90 };

        ok.Click += async (_, _) =>
        {
            ok.IsEnabled = false;
            var user = await auth.AuthenticateAsync(name.Text, password.Password);
            if (user is not null) { result = user; window.DialogResult = true; return; }
            attempts++;
            error.Text = "Benutzername oder Passwort stimmt nicht.";
            error.Visibility = Visibility.Visible;
            password.Password = "";
            await Task.Delay(Math.Min(attempts, 6) * 500);   // bremst wiederholtes Raten
            ok.IsEnabled = true;
            password.Focus();
        };

        window.Content = new StackPanel
        {
            Margin = new Thickness(24),
            Children =
            {
                new TextBlock { Text = "PEPOUT", FontSize = 22, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = "Bitte anmelden, um fortzufahren.", Opacity = 0.7, Margin = new Thickness(0, 2, 0, 16) },
                name, password, error,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
            },
        };
        window.Loaded += (_, _) => name.Focus();
        window.ShowDialog();
        return result;
    }
}
