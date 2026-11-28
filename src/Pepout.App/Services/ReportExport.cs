using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pepout.Core.Planning;

namespace Pepout.App.Services;

/// <summary>Wochenbericht als A4-PDF (Text bleibt durchsuchbar).</summary>
public static class ReportExport
{
    private static readonly Brush Ink = Brushes.Black;
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x55, 0x5B, 0x66));

    public static UIElement Build(WeekReport report)
    {
        var panel = new StackPanel { Width = 640, Background = Brushes.White };
        panel.Children.Add(new TextBlock { Text = report.Title, FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Ink });
        panel.Children.Add(new TextBlock { Text = report.Subtitle, FontSize = 13, Foreground = Muted, Margin = new Thickness(0, 2, 0, 14) });

        foreach (var s in report.Sections)
        {
            var color = s.Severity switch { CheckSeverity.Error => Color.FromRgb(0xB4, 0x1E, 0x1E), CheckSeverity.Warning => Color.FromRgb(0xA8, 0x6A, 0x00), _ => Color.FromRgb(0x1E, 0x7A, 0x3C) };
            panel.Children.Add(new TextBlock { Text = s.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(color), Margin = new Thickness(0, 12, 0, 4) });
            foreach (var line in s.Lines)
                panel.Children.Add(new TextBlock { Text = "• " + line, FontSize = 12, Foreground = Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 1, 0, 1) });
        }
        panel.Children.Add(new TextBlock { Text = $"Erstellt am {DateTime.Now:dd.MM.yyyy HH:mm} mit PEPOUT", FontSize = 10, Foreground = Muted, Margin = new Thickness(0, 18, 0, 0) });
        return panel;
    }

    public static void Save(WeekReport report, string path) =>
        PdfExport.Save(Build(report), path, a3: false, landscape: false, report.Title);
}
