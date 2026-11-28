using System.Windows;
using System.Windows.Controls;

namespace Pepout.App;

/// <summary>Kleine Eingabefenster (Datum, Text), im Stil der App.</summary>
public static class PromptWindow
{
    private static Window Build(string title, string prompt, UIElement input, out Button ok)
    {
        var window = new Window
        {
            Title = title, Width = 380, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow,
            Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow,
        };
        window.SetResourceReference(Control.BackgroundProperty, "ApplicationBackgroundBrush");
        window.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");

        ok = new Wpf.Ui.Controls.Button { Content = "OK", Appearance = Wpf.Ui.Controls.ControlAppearance.Primary, MinWidth = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Wpf.Ui.Controls.Button { Content = "Abbrechen", MinWidth = 90, IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { ok, cancel } };
        window.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children = { new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) }, input, buttons },
        };
        return window;
    }

    /// <returns>Gewähltes Datum oder null bei Abbruch.</returns>
    public static DateOnly? AskDate(string title, string prompt, DateOnly initial)
    {
        var picker = new DatePicker { SelectedDate = initial.ToDateTime(TimeOnly.MinValue), SelectedDateFormat = DatePickerFormat.Short };
        var window = Build(title, prompt, picker, out var ok);
        ok.Click += (_, _) => { window.DialogResult = picker.SelectedDate is not null; };
        return window.ShowDialog() == true && picker.SelectedDate is { } d ? DateOnly.FromDateTime(d) : null;
    }

    /// <returns>Eingegebenes Passwort oder null bei Abbruch.</returns>
    public static string? AskPassword(string title, string prompt)
    {
        var box = new Wpf.Ui.Controls.PasswordBox();
        var window = Build(title, prompt, box, out var ok);
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => box.Focus();
        return window.ShowDialog() == true ? box.Password : null;
    }

    /// <returns>Eingegebener Text oder null bei Abbruch.</returns>
    public static string? AskText(string title, string prompt, string initial = "", string placeholder = "")
    {
        var box = new Wpf.Ui.Controls.TextBox { Text = initial, PlaceholderText = placeholder };
        var window = Build(title, prompt, box, out var ok);
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return window.ShowDialog() == true ? box.Text : null;
    }
}
