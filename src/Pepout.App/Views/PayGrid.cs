using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Abrechnungstabelle: Person × Stunden, Zuschlagsstunden, Kosten und Verdienstgrenze.</summary>
public class PayGrid : UserControl
{
    private const double NameW = 230, StdW = 80, MoneyW = 100, LimitW = 190, RowH = 38, SectionH = 28;
    private static readonly CultureInfo De = new("de-DE");
    private PayViewModel? _vm;
    private double _scroll;

    public PayGrid()
    {
        DataContextChanged += (_, e) => { Unhook(); _vm = e.NewValue as PayViewModel; Hook(); Rebuild(); };
        Loaded += (_, _) => { Hook(); Rebuild(); };
        Unloaded += (_, _) => Unhook();
    }

    private void Hook() { if (_vm is null) return; _vm.Rebuilt -= Rebuild; _vm.Rebuilt += Rebuild; }
    private void Unhook() { if (_vm is not null) _vm.Rebuilt -= Rebuild; }

    private static Border Cell(string bgKey, Thickness? border = null)
    {
        var b = new Border { BorderThickness = border ?? new Thickness(0, 0, 0, 0.5) };
        b.SetResourceReference(Border.BackgroundProperty, bgKey);
        b.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
        return b;
    }

    private static void Put(Grid g, UIElement e, int row, int col, int colSpan = 1)
    {
        Grid.SetRow(e, row); Grid.SetColumn(e, col); Grid.SetColumnSpan(e, colSpan);
        g.Children.Add(e);
    }

    private static TextBlock Text(string text, double size = 12.5, bool bold = false, double opacity = 1, HorizontalAlignment h = HorizontalAlignment.Center) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Opacity = opacity,
        HorizontalAlignment = h, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static void Columns(Grid g, int rules)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameW) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(StdW) });
        for (var i = 0; i < rules; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 78 });
        for (var i = 0; i < 3; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MoneyW) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LimitW) });
        if (rules == 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;
        if (vm.Rows.Count == 0)
        {
            Content = new TextBlock { Text = $"Für {vm.Title} gibt es keine Stunden.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.65, FontSize = 13 };
            return;
        }

        var root = new Grid { SnapsToDevicePixels = true };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = BuildHeader(vm);
        var body = new ScrollViewer { Content = BuildBody(vm), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var footer = BuildFooter(vm);
        void Align() { var m = new Thickness(0, 0, Math.Max(0, body.ActualWidth - body.ViewportWidth), 0); header.Margin = m; footer.Margin = m; }
        body.ScrollChanged += (_, _) => { _scroll = body.VerticalOffset; Align(); };
        body.SizeChanged += (_, _) => Align();

        Grid.SetRow(header, 0); Grid.SetRow(body, 1); Grid.SetRow(footer, 2);
        root.Children.Add(header); root.Children.Add(body); root.Children.Add(footer);
        Content = root;
        var keep = _scroll;
        Dispatcher.BeginInvoke(() => body.ScrollToVerticalOffset(keep), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static Grid BuildHeader(PayViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        var rules = vm.Rules.Count;
        Columns(g, rules);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        var name = Cell(Palette.KeyHeader);
        var t = Text($"Abrechnung {vm.Title}", 13, bold: true, h: HorizontalAlignment.Left);
        t.Margin = new Thickness(14, 0, 0, 0);
        name.Child = t;
        Put(g, name, 0, 0);
        Put(g, HeadCell("Std"), 0, 1);
        for (var i = 0; i < rules; i++)
        {
            var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0));
            c.Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(vm.Rules[i].Name, 12, true), Text($"{vm.Rules[i].Percent:0.#} % · Std", 10, opacity: 0.6) } };
            Put(g, c, 0, 2 + i);
        }
        Put(g, HeadCell("Grundlohn"), 0, 2 + rules);
        Put(g, HeadCell("Zuschläge"), 0, 3 + rules);
        Put(g, HeadCell("Gesamt"), 0, 4 + rules);
        Put(g, HeadCell("Verdienstgrenze"), 0, 5 + rules);
        if (rules == 0) Put(g, Cell(Palette.KeyHeader), 0, 6);   // der dehnbare Rest bekommt den Kopfbalken mit
        return g;
    }

    private static Border HeadCell(string text)
    {
        var c = Cell(Palette.KeyHeader);
        c.Child = Text(text, 12, true);
        return c;
    }

    private static string Euro(double v) => v == 0 ? "–" : v.ToString("N0", De) + " €";

    private Grid BuildBody(PayViewModel vm)
    {
        var rules = vm.Rules.Count;
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, rules);
        var cols = g.ColumnDefinitions.Count;
        var r = 0;
        string? section = null;
        var zebra = false;

        foreach (var row in vm.Rows)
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
                var label = Text(section, 12.5, true, h: HorizontalAlignment.Left);
                label.Margin = new Thickness(12, 0, 0, 0);
                inner.Children.Add(label);
                head.Child = inner;
                Put(g, head, r, 0, cols);
                r++;
            }

            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });
            var strip = Cell(Palette.KeyCell);
            if (zebra) strip.Background = Palette.Zebra;
            Put(g, strip, r, 0, cols);

            var circle = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Palette.DeptBrush(row.SectionIndex), Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = row.Initial, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(Text(row.Name, 13, h: HorizontalAlignment.Left));
            var sub = new List<string>();
            if (row.VacationDays > 0) sub.Add($"{row.VacationDays} Urlaub");
            if (row.SickDays > 0) sub.Add($"{row.SickDays} krank");
            if (sub.Count > 0) texts.Children.Add(Text(string.Join(" · ", sub), 10.5, opacity: 0.6, h: HorizontalAlignment.Left));
            var dock = new DockPanel();
            DockPanel.SetDock(circle, Dock.Left);
            dock.Children.Add(circle);
            dock.Children.Add(texts);
            Put(g, new Border { Child = dock }, r, 0);

            Put(g, Text(row.Line.Hours.ToString("0.0", De), 13, true), r, 1);
            for (var i = 0; i < rules; i++)
            {
                var h = row.Line.SurchargeHours.GetValueOrDefault(vm.Rules[i].Name);
                Put(g, Text(h == 0 ? "–" : h.ToString("0.0", De), 12.5, opacity: h == 0 ? 0.4 : 1), r, 2 + i);
            }
            Put(g, Text(Euro(row.Line.BaseCost)), r, 2 + rules);
            Put(g, Text(Euro(row.Line.SurchargeCost)), r, 3 + rules);
            Put(g, Text(Euro(row.Line.Cost), 13, true), r, 4 + rules);
            Put(g, LimitCell(row), r, 5 + rules);
            r++;
            zebra = !zebra;
        }
        return g;
    }

    private static UIElement LimitCell(PayRow row)
    {
        if (row.Earnings is not { HasLimit: true } e) return Text("", 12);
        var brush = e.ProjectedExceeded ? Palette.Error : e.Used > 0.8 || e.Projected / e.Limit > 0.9 ? Palette.Warn : Palette.Ok;
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
        panel.Children.Add(new TextBlock
        {
            Text = $"{e.Projected.ToString("N0", De)} von {e.Limit.ToString("N0", De)} €", FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            ToolTip = $"Bisher verdient: {e.Earned.ToString("N0", De)} €\nHochrechnung mit geplanten Diensten: {e.Projected.ToString("N0", De)} €\nGrenze: {e.Limit.ToString("N0", De)} €",
        });
        panel.Children.Add(new ProgressBar { Height = 4, Margin = new Thickness(0, 4, 0, 0), Minimum = 0, Maximum = Math.Max(e.Limit, e.Projected), Value = e.Projected, Foreground = brush, IsHitTestVisible = false });
        return panel;
    }

    private static Grid BuildFooter(PayViewModel vm)
    {
        var rules = vm.Rules.Count;
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, rules);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
        var top = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top };
        top.SetResourceReference(Border.BackgroundProperty, Palette.KeyGrid);
        Put(g, top, 0, 0, g.ColumnDefinitions.Count);

        var label = Cell(Palette.KeyHeader);
        var t = Text("Gesamt", 12.5, true, h: HorizontalAlignment.Left);
        t.Margin = new Thickness(14, 0, 0, 0);
        label.Child = t;
        Put(g, label, 0, 0);
        void Put1(UIElement e, int col) { var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0, 0)); c.Child = e; Put(g, c, 0, col); }
        Put1(Text(vm.Rows.Sum(r => r.Line.Hours).ToString("0.0", De), 13, true), 1);
        for (var i = 0; i < rules; i++) Put1(Text(vm.Rows.Sum(r => r.Line.SurchargeHours.GetValueOrDefault(vm.Rules[i].Name)).ToString("0.0", De), 12.5, true), 2 + i);
        Put1(Text(Euro(vm.Rows.Sum(r => r.Line.BaseCost)), 12.5, true), 2 + rules);
        Put1(Text(Euro(vm.Rows.Sum(r => r.Line.SurchargeCost)), 12.5, true), 3 + rules);
        Put1(Text(Euro(vm.Rows.Sum(r => r.Line.Cost)), 13, true), 4 + rules);
        Put1(Text("", 12), 5 + rules);
        if (rules == 0) Put1(Text("", 12), 6);
        return g;
    }
}
