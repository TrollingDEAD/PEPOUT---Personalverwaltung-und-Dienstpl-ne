using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;
using Pepout.Core.Planning;

namespace Pepout.App.Views;

/// <summary>
/// Jahresübersicht: Personen × Kalenderwochen als Heatmap der Urlaubstage. Darunter die gleichzeitig Abwesenden und die Sperren.
/// Ein Klick auf eine Woche öffnet den Monat dazu.
/// </summary>
public class VacationYearGrid : UserControl
{
    private const double NameW = 250, StatW = 150, RowH = 30, SectionH = 28;
    private static readonly CultureInfo De = new("de-DE");
    private static readonly Brush BlockTint = Frozen("#66F97316");
    private VacationViewModel? _vm;
    private double _scroll;

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public VacationYearGrid()
    {
        DataContextChanged += (_, e) =>
        {
            Unhook();
            _vm = e.NewValue as VacationViewModel;
            Hook();
            Rebuild();
        };
        Loaded += (_, _) => { Hook(); Rebuild(); };
        Unloaded += (_, _) => Unhook();
    }

    private void Hook()
    {
        if (_vm is null) return;
        _vm.MonthRebuilt -= Rebuild;
        _vm.MonthRebuilt += Rebuild;
    }

    private void Unhook()
    {
        if (_vm is not null) _vm.MonthRebuilt -= Rebuild;
    }

    private static Border Cell(string bgKey, Thickness? border = null)
    {
        var b = new Border { BorderThickness = border ?? new Thickness(0, 0, 0, 0.5) };
        b.SetResourceReference(Border.BackgroundProperty, bgKey);
        b.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
        return b;
    }

    private static void Put(Grid g, UIElement e, int row, int col, int rowSpan = 1, int colSpan = 1)
    {
        Grid.SetRow(e, row); Grid.SetColumn(e, col);
        Grid.SetRowSpan(e, rowSpan); Grid.SetColumnSpan(e, colSpan);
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
        for (var i = 0; i < weeks; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 14 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(StatW) });
    }

    private static Brush Heat(int days)
    {
        var alpha = (byte)Math.Clamp(70 + days * 30, 70, 230);
        var b = new SolidColorBrush(Color.FromArgb(alpha, 0x43, 0xA0, 0x47));
        b.Freeze();
        return b;
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;
        var weeks = vm.YearWeeks;
        var n = weeks.Count;

        var root = new Grid { SnapsToDevicePixels = true };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = BuildHeader(vm, weeks);
        var body = new ScrollViewer { Content = BuildBody(vm, weeks), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var footer = BuildFooter(vm, weeks);

        void Align() { var m = new Thickness(0, 0, Math.Max(0, body.ActualWidth - body.ViewportWidth), 0); header.Margin = m; footer.Margin = m; }
        body.ScrollChanged += (_, _) => { _scroll = body.VerticalOffset; Align(); };
        body.SizeChanged += (_, _) => Align();

        Grid.SetRow(header, 0); Grid.SetRow(body, 1); Grid.SetRow(footer, 2);
        root.Children.Add(header); root.Children.Add(body); root.Children.Add(footer);
        Content = root;

        var keep = _scroll;
        Dispatcher.BeginInvoke(() => body.ScrollToVerticalOffset(keep), System.Windows.Threading.DispatcherPriority.Loaded);
        _ = n;
    }

    private Grid BuildHeader(VacationViewModel vm, IReadOnlyList<DateOnly> weeks)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, weeks.Count);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
        var thisWeek = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today));

        var name = Cell(Palette.KeyHeader);
        name.Child = Text($"{vm.YearTitle}", 15, bold: true, h: HorizontalAlignment.Left);
        ((TextBlock)name.Child).Margin = new Thickness(14, 0, 0, 0);
        Grid.SetRowSpan(name, 2);
        Put(g, name, 0, 0);

        // Monatsbänder: ein Etikett über den Wochen, die überwiegend in den Monat fallen
        var i = 0;
        while (i < weeks.Count)
        {
            var month = weeks[i].AddDays(3).Month;
            var year = weeks[i].AddDays(3).Year;
            var j = i;
            while (j + 1 < weeks.Count && weeks[j + 1].AddDays(3).Month == month && weeks[j + 1].AddDays(3).Year == year) j++;
            var band = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0.5));
            band.Child = Text(De.DateTimeFormat.GetAbbreviatedMonthName(month), 12, bold: true);
            Put(g, band, 0, 1 + i, 1, j - i + 1);
            i = j + 1;
        }

        for (var w = 0; w < weeks.Count; w++)
        {
            var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0.5));
            if (weeks[w] == thisWeek) c.Background = Palette.AccentTint(0.28);
            c.ToolTip = $"KW {WeekMath.IsoWeek(weeks[w].AddDays(3))} · ab {weeks[w]:dd.MM.}";
            if (w % 2 == 0) c.Child = Text(WeekMath.IsoWeek(weeks[w].AddDays(3)).ToString(), 9.5, opacity: 0.65);
            Put(g, c, 1, 1 + w);
        }

        var s = Cell(Palette.KeyHeader);
        s.Child = Text("Genommen / Anspruch", 11.5, bold: true);
        Grid.SetRowSpan(s, 2);
        Put(g, s, 0, weeks.Count + 1);
        return g;
    }

    private Grid BuildBody(VacationViewModel vm, IReadOnlyList<DateOnly> weeks)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, weeks.Count);
        var thisWeek = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today));
        var r = 0;
        string? section = null;
        var zebra = false;

        foreach (var row in vm.YearRows)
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

            var nameCell = new Border { Background = Brushes.Transparent };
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
            dock.Children.Add(Text(row.Employee.DisplayName, 12.5, h: HorizontalAlignment.Left));
            nameCell.Child = dock;
            Put(g, nameCell, r, 0);

            for (var w = 0; w < weeks.Count; w++)
            {
                var v = row.Vacation[w];
                var k = row.Sick[w];
                var cell = new Border { BorderThickness = new Thickness(0, 0, 0.5, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
                cell.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
                if (weeks[w] == thisWeek) cell.Background = Palette.AccentTint(0.1);

                if (v > 0 || k > 0)
                {
                    var tip = new List<string>();
                    if (v > 0) tip.Add($"{v} Urlaubstag{(v == 1 ? "" : "e")}");
                    if (k > 0) tip.Add($"{k} Krankheitstag{(k == 1 ? "" : "e")}");
                    cell.ToolTip = $"{row.Employee.DisplayName} · KW {WeekMath.IsoWeek(weeks[w].AddDays(3))}\n{string.Join(" · ", tip)}";
                    cell.Child = new Border
                    {
                        Margin = new Thickness(1, 4, 1, 4), CornerRadius = new CornerRadius(3),
                        Background = v > 0 ? Heat(v) : Palette.Sick,
                        Child = v > 0 ? Text(v.ToString(), 9.5, bold: true) : null,
                    };
                }
                var monday = weeks[w];
                cell.MouseLeftButtonUp += async (_, _) => await vm.OpenMonthAsync(monday.AddDays(3));
                Put(g, cell, r, 1 + w);
            }

            var rest = row.Rest;
            var stat = Cell(Palette.KeyCell, new Thickness(0.5, 0, 0, 0));
            stat.Background = Brushes.Transparent;
            var txt = Text($"{row.Taken} / {row.Entitlement}", 12.5, bold: true);
            if (rest < 0) txt.Foreground = Palette.Error;
            stat.Child = txt;
            stat.ToolTip = rest >= 0 ? $"Noch {rest} Tage übrig" : $"{-rest} Tage zu viel";
            Put(g, stat, r, weeks.Count + 1);

            r++;
            zebra = !zebra;
        }

        if (r == 0)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(100) });
            Put(g, Text("Noch keine Mitarbeiter – unter „Mitarbeiter“ anlegen oder einen Plan importieren.", 13, opacity: 0.65), 0, 0, 1, weeks.Count + 2);
        }
        return g;
    }

    private Grid BuildFooter(VacationViewModel vm, IReadOnlyList<DateOnly> weeks)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, weeks.Count);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
        var limit = vm.MaxParallel;

        var top = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top };
        top.SetResourceReference(Border.BackgroundProperty, Palette.KeyGrid);
        Put(g, top, 0, 0, 1, weeks.Count + 2);

        void Label(int row, string title, string sub)
        {
            var c = Cell(Palette.KeyHeader);
            c.Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                Children = { Text(title, 12.5, bold: true), Text("  " + sub, 10.5, opacity: 0.6) },
            };
            Put(g, c, row, 0);
        }
        Label(0, "Gleichzeitig weg", $"Maximum je Woche, Limit {limit}");
        Label(1, "Sperren", "orange = Urlaubssperre");

        for (var w = 0; w < weeks.Count; w++)
        {
            var n = w < vm.YearConcurrent.Length ? vm.YearConcurrent[w] : 0;
            var cell = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0));
            if (n > 0)
            {
                cell.Child = new Border
                {
                    Margin = new Thickness(1, 4, 1, 4), CornerRadius = new CornerRadius(3), Background = n > limit ? Palette.Error : Palette.Vacation,
                    Child = Text(n.ToString(), 9.5, bold: true), ToolTip = n > limit ? $"Bis zu {n} gleichzeitig – erlaubt sind {limit}" : $"Bis zu {n} gleichzeitig",
                };
            }
            Put(g, cell, 0, 1 + w);

            var monday = weeks[w];
            var sunday = monday.AddDays(6);
            var blocks = vm.BlockList.Where(b => b.From <= sunday && b.To >= monday).ToList();
            var bc = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0));
            if (blocks.Count > 0)
            {
                bc.Background = BlockTint;
                bc.ToolTip = string.Join("\n", blocks.Select(b => $"{b.Target}: {b.From:dd.MM.}–{b.To:dd.MM.}" + (string.IsNullOrWhiteSpace(b.Reason) ? "" : $" ({b.Reason})")));
            }
            Put(g, bc, 1, 1 + w);
        }
        return g;
    }
}
