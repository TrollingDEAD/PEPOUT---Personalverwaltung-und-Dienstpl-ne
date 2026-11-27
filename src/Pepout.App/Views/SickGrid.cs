using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Heatmap Personen × 12 Monate mit Summen. Je mehr Krankheitstage, desto kräftiger die Zelle.</summary>
public class SickGrid : UserControl
{
    private const double NameW = 250, TotalW = 90, RowH = 34, SectionH = 28;
    private static readonly CultureInfo De = new("de-DE");
    private SickViewModel? _vm;
    private double _scroll;

    public SickGrid()
    {
        DataContextChanged += (_, e) => { Unhook(); _vm = e.NewValue as SickViewModel; Hook(); Rebuild(); };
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

    private static void Columns(Grid g)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameW) });
        for (var i = 0; i < 12; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 40 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TotalW) });
    }

    private static Brush Heat(int days, int max)
    {
        var f = max <= 0 ? 0 : (double)days / max;
        var alpha = (byte)Math.Clamp(60 + f * 170, 60, 230);
        var b = new SolidColorBrush(Color.FromArgb(alpha, 0xE5, 0x73, 0x73));
        b.Freeze();
        return b;
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;

        if (vm.Rows.Count == 0)
        {
            Content = new TextBlock
            {
                Text = $"Keine Krankheitstage in {vm.Year}.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.65, FontSize = 13,
            };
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

    private static Grid BuildHeader(SickViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        var name = Cell(Palette.KeyHeader);
        var t = Text($"Krankheitstage {vm.Year}", 13, bold: true, h: HorizontalAlignment.Left);
        t.Margin = new Thickness(14, 0, 0, 0);
        name.Child = t;
        Put(g, name, 0, 0);
        var thisMonth = vm.Year == DateTime.Today.Year ? DateTime.Today.Month : 0;
        for (var m = 0; m < 12; m++)
        {
            var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0.5));
            if (m + 1 == thisMonth) c.Background = Palette.AccentTint(0.22);
            c.Child = Text(De.DateTimeFormat.GetAbbreviatedMonthName(m + 1).TrimEnd('.'), 12, bold: true);
            Put(g, c, 0, 1 + m);
        }
        var sum = Cell(Palette.KeyHeader);
        sum.Child = Text("Summe", 12, bold: true);
        Put(g, sum, 0, 13);
        return g;
    }

    private static Grid BuildBody(SickViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
        var r = 0;
        string? section = null;
        var zebra = false;

        foreach (var row in vm.Rows)
        {
            if (row.Department != section)
            {
                section = row.Department;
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
                Put(g, head, r, 0, 1, 14);
                r++;
            }

            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });
            var strip = Cell(Palette.KeyCell);
            if (zebra) strip.Background = Palette.Zebra;
            Put(g, strip, r, 0, 1, 14);

            var circle = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Palette.DeptBrush(row.SectionIndex), Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = row.Initial, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            var dock = new DockPanel();
            DockPanel.SetDock(circle, Dock.Left);
            dock.Children.Add(circle);
            dock.Children.Add(Text(row.Name, 13, h: HorizontalAlignment.Left));
            Put(g, new Border { Child = dock }, r, 0);

            for (var m = 0; m < 12; m++)
            {
                var days = row.Months[m];
                var cell = new Border { BorderThickness = new Thickness(0, 0, 0.5, 0) };
                cell.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
                if (days > 0)
                {
                    cell.Child = new Border
                    {
                        Margin = new Thickness(2, 4, 2, 4), CornerRadius = new CornerRadius(5), Background = Heat(days, vm.MaxCell),
                        Child = Text(days.ToString(), 12, bold: true),
                        ToolTip = $"{row.Name} · {De.DateTimeFormat.GetMonthName(m + 1)}: {days} Krankheitstag{(days == 1 ? "" : "e")}",
                    };
                }
                Put(g, cell, r, 1 + m);
            }

            var total = Text(row.Total.ToString(), 13, bold: true);
            Put(g, total, r, 13);

            r++;
            zebra = !zebra;
        }
        return g;
    }

    private static Grid BuildFooter(SickViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });

        var top = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top };
        top.SetResourceReference(Border.BackgroundProperty, Palette.KeyGrid);
        Put(g, top, 0, 0, 1, 14);

        var label = Cell(Palette.KeyHeader);
        var t = Text("Alle zusammen", 12.5, bold: true, h: HorizontalAlignment.Left);
        t.Margin = new Thickness(14, 0, 0, 0);
        label.Child = t;
        Put(g, label, 0, 0);

        for (var m = 0; m < 12; m++)
        {
            var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0));
            c.Child = Text(vm.MonthTotals[m] == 0 ? "–" : vm.MonthTotals[m].ToString(), 12, bold: true, opacity: vm.MonthTotals[m] == 0 ? 0.4 : 1);
            Put(g, c, 0, 1 + m);
        }
        var sum = Cell(Palette.KeyHeader);
        sum.Child = Text(vm.TotalDays.ToString(), 13, bold: true);
        Put(g, sum, 0, 13);
        return g;
    }
}
