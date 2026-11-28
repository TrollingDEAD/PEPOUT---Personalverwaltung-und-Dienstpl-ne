using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Druckfassung des Einzelplans (A4 quer): schwarz auf weiß, ohne Bedienelemente.</summary>
public static class PersonPlanPrint
{
    private static readonly Brush Line = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8));
    private static readonly Brush Shade = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
    private static readonly Brush Head = new SolidColorBrush(Color.FromRgb(0xE2, 0xE2, 0xE2));

    private static TextBlock T(string text, double size, bool bold = false, double opacity = 1, HorizontalAlignment h = HorizontalAlignment.Center) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, Foreground = Brushes.Black, Opacity = opacity,
        HorizontalAlignment = h, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
    };

    private static Border Box(UIElement child, Brush? fill = null) =>
        new() { Child = child, Background = fill ?? Brushes.White, BorderBrush = Line, BorderThickness = new Thickness(0.5) };

    public static UIElement Build(PersonPlanViewModel vm)
    {
        var root = new StackPanel { Width = 1060, Background = Brushes.White };
        root.Children.Add(T(vm.SelectedEmployee?.DisplayName ?? "Einzelplan", 26, bold: true, h: HorizontalAlignment.Left));
        var first = vm.Weeks.FirstOrDefault();
        var last = vm.Weeks.LastOrDefault();
        if (first is not null && last is not null)
            root.Children.Add(new TextBlock
            {
                Text = $"Dienstplan {first.Monday:dd.MM.yyyy} – {last.Monday.AddDays(6):dd.MM.yyyy} (KW {first.Label[3..]} bis {last.Label[3..]})",
                FontSize = 14, Foreground = Brushes.Black, Opacity = 0.7, Margin = new Thickness(0, 2, 0, 12),
            });

        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        for (var i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });

        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        Place(g, Box(T("Woche", 13, true), Head), 0, 0);
        for (var d = 0; d < 7; d++) Place(g, Box(T(vm.DayHeads[d], 13, true), Head), 0, 1 + d);
        Place(g, Box(T("Std / Soll", 13, true), Head), 0, 8);

        var r = 1;
        foreach (var week in vm.Weeks)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(54) });
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { T(week.Label, 13, true), T(week.Range, 10, opacity: 0.65) } };
            Place(g, Box(label, Shade), r, 0);

            for (var d = 0; d < 7; d++)
            {
                var day = week.Days[d];
                var cell = new Grid();
                cell.Children.Add(new TextBlock
                {
                    Text = day.Date.ToString("dd.MM."), FontSize = 8.5, Foreground = Brushes.Black, Opacity = 0.55, Margin = new Thickness(4, 2, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                });
                var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
                var text = day.Text;
                if (day.IsHoliday && text == "") text = "Feiertag";
                content.Children.Add(T(text, 13, bold: true));
                if (day.IsHoliday) content.Children.Add(T(day.HolidayName ?? "", 8.5, opacity: 0.65));
                else if (day.Hours != "") content.Children.Add(T(day.Hours, 9.5, opacity: 0.65));
                cell.Children.Add(content);
                var shade = d >= 5 || day.IsHoliday ? Shade : Brushes.White;
                Place(g, Box(cell, shade), r, 1 + d);
            }

            var sum = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { T(week.SumText, 13, true) } };
            if (week.DeltaText != "") sum.Children.Add(T(week.DeltaText, 10, opacity: 0.7));
            Place(g, Box(sum), r, 8);
            r++;
        }
        root.Children.Add(g);

        var stats = string.Join("   ·   ", vm.Stats.Select(s => $"{s.Label}: {s.Value}"));
        root.Children.Add(new TextBlock { Text = stats, FontSize = 12, Foreground = Brushes.Black, Margin = new Thickness(0, 12, 0, 0) });
        root.Children.Add(new TextBlock
        {
            Text = $"Erstellt am {DateTime.Today:dd.MM.yyyy} mit PEPOUT · Änderungen vorbehalten", FontSize = 9.5, Foreground = Brushes.Black, Opacity = 0.5, Margin = new Thickness(0, 4, 0, 0),
        });
        return root;
    }

    /// <summary>Druckfassung der Jahresübersicht einer Person.</summary>
    public static UIElement BuildYear(PersonPlanViewModel vm)
    {
        var root = new StackPanel { Width = 1000, Background = Brushes.White };
        root.Children.Add(T(vm.SelectedEmployee?.DisplayName ?? "Jahresübersicht", 26, bold: true, h: HorizontalAlignment.Left));
        root.Children.Add(new TextBlock { Text = $"Jahresübersicht {vm.Year}", FontSize = 14, Foreground = Brushes.Black, Opacity = 0.7, Margin = new Thickness(0, 2, 0, 12) });

        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        for (var i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var heads = new[] { "Monat", "Arbeitstage", "Stunden", "Urlaub", "Krank", "Schule/Seminar", "Sonntage", "Feiertage" };
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        for (var c = 0; c < heads.Length; c++) Place(g, Box(T(heads[c], 12, true), Head), 0, c);

        var r = 1;
        foreach (var row in vm.YearRows)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            var values = new[] { row.Month, row.WorkDays.ToString(), row.Hours, row.Vacation.ToString(), row.Sick.ToString(), row.Other.ToString(), row.Sundays.ToString(), row.Holidays.ToString() };
            for (var c = 0; c < values.Length; c++)
                Place(g, Box(T(values[c], 12, row.IsTotal), row.IsTotal ? Shade : Brushes.White), r, c);
            r++;
        }
        root.Children.Add(g);
        root.Children.Add(new TextBlock { Text = string.Join("   ·   ", vm.YearStats.Select(s => $"{s.Label}: {s.Value}")), FontSize = 12, Foreground = Brushes.Black, Margin = new Thickness(0, 12, 0, 0) });
        root.Children.Add(new TextBlock { Text = $"Erstellt am {DateTime.Today:dd.MM.yyyy} mit PEPOUT", FontSize = 9.5, Foreground = Brushes.Black, Opacity = 0.5, Margin = new Thickness(0, 4, 0, 0) });
        return root;
    }

    private static void Place(Grid g, UIElement e, int row, int col)
    {
        Grid.SetRow(e, row); Grid.SetColumn(e, col);
        g.Children.Add(e);
    }
}
