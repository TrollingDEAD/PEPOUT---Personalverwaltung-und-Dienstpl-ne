using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pepout.App.ViewModels;
using Pepout.Core.Planning;

namespace Pepout.App.Views;

/// <summary>Wochenverlauf: Personen × Kalenderwochen des Jahres. Die Farbe zeigt die Abweichung der Wochenstunden vom Soll.</summary>
public class WeekHistoryGrid : UserControl
{
    private const double NameW = 230, TotalW = 110, RowH = 30, SectionH = 28;
    private static readonly CultureInfo De = new("de-DE");
    private static readonly Brush Over = Tint(0xB0, 0xE3, 0xA3, 0x3B), Under = Tint(0xB0, 0xE5, 0x73, 0x73), Fine = Tint(0x90, 0x4C, 0xB8, 0x6A), Neutral = Tint(0x55, 0x90, 0xA4, 0xAE);
    private EvaluationViewModel? _vm;
    private double _scroll;

    private static Brush Tint(byte a, byte r, byte g, byte b) { var br = new SolidColorBrush(Color.FromArgb(a, r, g, b)); br.Freeze(); return br; }

    public WeekHistoryGrid()
    {
        DataContextChanged += (_, e) => { Unhook(); _vm = e.NewValue as EvaluationViewModel; Hook(); Rebuild(); };
        Loaded += (_, _) => { Hook(); Rebuild(); };
        Unloaded += (_, _) => Unhook();
    }

    private void Hook() { if (_vm is null) return; _vm.HistoryRebuilt -= Rebuild; _vm.HistoryRebuilt += Rebuild; }
    private void Unhook() { if (_vm is not null) _vm.HistoryRebuilt -= Rebuild; }

    private static Border Cell(string bgKey, Thickness? border = null)
    {
        var b = new Border { BorderThickness = border ?? new Thickness(0, 0, 0, 0.5) };
        b.SetResourceReference(Border.BackgroundProperty, bgKey);
        b.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
        return b;
    }

    private static void Put(Grid g, UIElement e, int row, int col, int rowSpan = 1, int colSpan = 1)
    {
        Grid.SetRow(e, row); Grid.SetColumn(e, col); Grid.SetRowSpan(e, rowSpan); Grid.SetColumnSpan(e, colSpan);
        g.Children.Add(e);
    }

    private static TextBlock Text(string text, double size = 12, bool bold = false, double opacity = 1, HorizontalAlignment h = HorizontalAlignment.Center) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Opacity = opacity,
        HorizontalAlignment = h, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static void Columns(Grid g, int weeks)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameW) });
        for (var i = 0; i < weeks; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 17 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TotalW) });
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;
        if (vm.HistoryRows.Count == 0)
        {
            Content = new TextBlock
            {
                Text = $"Für {vm.HistoryYear} gibt es noch keine Planeinträge.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.65, FontSize = 13,
            };
            return;
        }

        var root = new Grid { SnapsToDevicePixels = true };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = BuildHeader(vm);
        var body = new ScrollViewer { Content = BuildBody(vm), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var legend = BuildLegend();

        void Align() { header.Margin = new Thickness(0, 0, Math.Max(0, body.ActualWidth - body.ViewportWidth), 0); }
        body.ScrollChanged += (_, _) => { _scroll = body.VerticalOffset; Align(); };
        body.SizeChanged += (_, _) => Align();

        Grid.SetRow(header, 0); Grid.SetRow(body, 1); Grid.SetRow(legend, 2);
        root.Children.Add(header); root.Children.Add(body); root.Children.Add(legend);
        Content = root;

        var keep = _scroll;
        Dispatcher.BeginInvoke(() => body.ScrollToVerticalOffset(keep), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static Grid BuildHeader(EvaluationViewModel vm)
    {
        var weeks = vm.HistoryWeeks;
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, weeks.Count);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });

        var name = Cell(Palette.KeyHeader);
        var t = Text($"Stunden je Woche {vm.HistoryYear}", 13, bold: true, h: HorizontalAlignment.Left);
        t.Margin = new Thickness(14, 0, 0, 0);
        name.Child = t;
        Grid.SetRowSpan(name, 2);
        Put(g, name, 0, 0);

        var i = 0;
        while (i < weeks.Count)
        {
            var month = weeks[i].AddDays(3).Month;
            var j = i;
            while (j + 1 < weeks.Count && weeks[j + 1].AddDays(3).Month == month) j++;
            var band = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0.5));
            band.Child = Text(De.DateTimeFormat.GetAbbreviatedMonthName(month).TrimEnd('.'), 11.5, bold: true);
            Put(g, band, 0, 1 + i, 1, j - i + 1);
            i = j + 1;
        }

        var thisWeek = WeekMath.MondayOf(vm.HistoryToday);
        for (var w = 0; w < weeks.Count; w++)
        {
            var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0.5));
            if (weeks[w] == thisWeek) c.Background = Palette.AccentTint(0.28);
            c.ToolTip = $"KW {WeekMath.IsoWeek(weeks[w].AddDays(3))} · ab {weeks[w]:dd.MM.}";
            if (w % 2 == 0) c.Child = Text(WeekMath.IsoWeek(weeks[w].AddDays(3)).ToString(), 9.5, opacity: 0.65);
            Put(g, c, 1, 1 + w);
        }

        var sum = Cell(Palette.KeyHeader);
        sum.Child = Text("Jahr gesamt", 12, bold: true);
        Grid.SetRowSpan(sum, 2);
        Put(g, sum, 0, weeks.Count + 1);
        return g;
    }

    private static Grid BuildBody(EvaluationViewModel vm)
    {
        var weeks = vm.HistoryWeeks;
        var warn = Math.Max(0.5, vm.Config.WeekDiffWarn);
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, weeks.Count);
        var thisWeek = WeekMath.MondayOf(vm.HistoryToday);
        var r = 0;
        string? section = null;
        var zebra = false;

        foreach (var row in vm.HistoryRows)
        {
            if (row.Section != section)
            {
                section = row.Section;
                zebra = false;
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SectionH) });
                var head = Cell(Palette.KeySection);
                var inner = new DockPanel();
                var stripe = new Border { Width = 5, Background = Palette.DeptBrush(row.SectionIndex) };
                DockPanel.SetDock(stripe, Dock.Left);
                inner.Children.Add(stripe);
                var label = Text(section, 12.5, bold: true, h: HorizontalAlignment.Left);
                label.Margin = new Thickness(12, 0, 0, 0);
                inner.Children.Add(label);
                head.Child = inner;
                Put(g, head, r, 0, 1, weeks.Count + 2);
                r++;
            }

            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });
            var strip = Cell(Palette.KeyCell);
            if (zebra) strip.Background = Palette.Zebra;
            Put(g, strip, r, 0, 1, weeks.Count + 2);

            var circle = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Palette.DeptBrush(row.SectionIndex), Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(row.Employee.LastName) ? "?" : row.Employee.LastName.Trim()[..1].ToUpperInvariant(),
                    Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var dock = new DockPanel();
            DockPanel.SetDock(circle, Dock.Left);
            dock.Children.Add(circle);
            dock.Children.Add(Text(row.Name, 12.5, h: HorizontalAlignment.Left));
            Put(g, new Border { Child = dock }, r, 0);

            for (var w = 0; w < weeks.Count; w++)
            {
                var cell = new Border { BorderThickness = new Thickness(0, 0, 0.5, 0) };
                cell.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
                if (weeks[w] == thisWeek) cell.Background = Palette.AccentTint(0.1);
                if (row.HasData[w])
                {
                    var h = row.Hours[w];
                    var d = h - row.Soll;
                    var brush = row.Soll <= 0 ? Neutral : Math.Abs(d) <= warn ? Fine : d > 0 ? Over : Under;
                    var past = weeks[w] <= thisWeek;
                    cell.Child = new Border
                    {
                        Margin = new Thickness(1, 3, 1, 3), CornerRadius = new CornerRadius(3), Background = brush, Opacity = past ? 1 : 0.55,
                        Child = Text(h.ToString("0", De), 9.5, bold: true),
                        ToolTip = $"{row.Name} · KW {WeekMath.IsoWeek(weeks[w].AddDays(3))}{(past ? "" : " (geplant)")}\n{h.ToString("0.0", De)} Std" +
                                  (row.Soll > 0 ? $" bei Soll {row.Soll:0.#} ({(d > 0 ? "+" : "")}{d.ToString("0.0", De)})" : ""),
                    };
                }
                Put(g, cell, r, 1 + w);
            }

            var soll = row.Soll > 0 ? $" / {row.Soll * row.HasData.Count(x => x):0}" : "";
            Put(g, Text($"{row.Total.ToString("0", De)}{soll}", 12, bold: true), r, weeks.Count + 1);

            r++;
            zebra = !zebra;
        }
        return g;
    }

    private static UIElement BuildLegend()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 8, 14, 8) };
        void Item(Brush brush, string text)
        {
            panel.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Background = brush, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(new TextBlock { Text = text, FontSize = 11.5, Opacity = 0.75, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        Item(Fine, "im Soll");
        Item(Over, "über Soll");
        Item(Under, "unter Soll");
        Item(Neutral, "ohne Soll (Aushilfe)");
        panel.Children.Add(new TextBlock { Text = "Blasse Felder = noch geplant · Zahl = Stunden der Woche · Ist-Buchungen zählen vor dem Plan", FontSize = 11.5, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center });
        var b = Cell(Palette.KeyHeader, new Thickness(0, 1, 0, 0));
        b.Child = panel;
        return b;
    }
}
