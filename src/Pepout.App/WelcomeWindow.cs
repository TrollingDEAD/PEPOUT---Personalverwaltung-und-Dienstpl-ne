using System.Windows;
using System.Windows.Controls;

namespace Pepout.App;

public enum WelcomeChoice { Demo, Import, Empty }

/// <summary>Erster Start ohne Daten: Beispieldaten ausprobieren, vorhandenen Plan importieren oder leer anfangen.</summary>
public static class WelcomeWindow
{
    public static WelcomeChoice Prompt()
    {
        var choice = WelcomeChoice.Empty;
        var window = new Window
        {
            Title = "Willkommen bei PEPOUT", Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow,
            Owner = Application.Current?.MainWindow,
        };
        window.SetResourceReference(Control.BackgroundProperty, "ApplicationBackgroundBrush");
        window.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");

        Wpf.Ui.Controls.Button Option(string title, string text, WelcomeChoice c, bool primary = false)
        {
            var b = new Wpf.Ui.Controls.Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(16, 12, 16, 12),
                Appearance = primary ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary,
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14 },
                        new TextBlock { Text = text, FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) },
                    },
                },
            };
            b.Click += (_, _) => { choice = c; window.DialogResult = true; };
            return b;
        }

        window.Content = new StackPanel
        {
            Margin = new Thickness(24),
            Children =
            {
                new TextBlock { Text = "Willkommen bei PEPOUT", FontSize = 22, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = "Hier ist noch alles leer. Wie möchtest du anfangen?", Opacity = 0.75, Margin = new Thickness(0, 4, 0, 18) },
                Option("Mit Beispieldaten ausprobieren", "Zwölf erfundene Personen mit Standardwochen und zwei fertig geplanten Wochen. Du kannst alles in Ruhe testen und die Beispieldaten später mit einem Klick wieder entfernen.", WelcomeChoice.Demo, primary: true),
                Option("Bisherigen Plan importieren", "Liest eine Tabelle (.ods oder .xlsx) mit deinen Wochenplänen ein – Personal, Abteilungen, Schichten und Fähigkeiten werden übernommen.", WelcomeChoice.Import),
                Option("Leer anfangen", "Personal und Abteilungen legst du selbst unter „Mitarbeiter“ an.", WelcomeChoice.Empty),
                new TextBlock { Text = "Tipp: Mit Strg+K findest du jede Seite, Person und Woche per Tastatur.", FontSize = 11.5, Opacity = 0.6, Margin = new Thickness(0, 6, 0, 0) },
            },
        };
        window.ShowDialog();
        return choice;
    }
}
