using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pepout.App.ViewModels;
using Pepout.Core.Planning;

namespace Pepout.App.Views;

/// <summary>
/// Zeitstrahl eines Tages: Zeitachse oben und Besetzung unten bleiben stehen, dazwischen scrollen die Personen nach Abteilung.
/// Klick auf eine Person simuliert ihren Ausfall.
/// </summary>
public class DayTimelineGrid : UserControl
{
    private const double NameW = 262, RowH = 40, SectionH = 28, FooterH = 30;
    private static readonly Brush OkSoft = Frozen("#664CB86A"), ErrorSoft = Frozen("#66F0605A"), NeutralSoft = Frozen("#22808080");

    private DayViewModel? _vm;
    private double _scroll;

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public DayTimelineGrid()
    {
        DataContextChanged += (_, e) =>
        {
            Unhook();
            _vm = e.NewValue as DayViewModel;
            Hook();
            Rebuild();
        };
        Loaded += (_, _) => { Hook(); Rebuild(); };
        Unloaded += (_, _) => Unhook();
    }

    private void Hook()
    {
        if (_vm is null) return;
        _vm.Rebuilt -= Rebuild;
        _vm.Rebuilt += Rebuild;
    }

    private void Unhook()
    {
        if (_vm is not null) _vm.Rebuilt -= Rebuild;
    }

    // ------------------------------------------------------------------ Bausteine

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

    private static void Columns(Grid g, int slots)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameW) });
        for (var i = 0; i < slots; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 34 });
    }

    private static Border Pill(string text, Brush bg, string tip) => new()
    {
        CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(4, 0, 0, 0), Background = bg, ToolTip = tip,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold },
    };

    // ------------------------------------------------------------------ Aufbau

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;
        var cfg = vm.Config;
        var slots = SlotCoverage.Slots(cfg);
        var n = slots.Count;

        var root = new Grid { SnapsToDevicePixels = true };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = BuildHeader(vm, slots);
        var body = new ScrollViewer
        {
            Content = BuildBody(vm, slots), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var footer = BuildFooter(vm, slots);

        // Kopf und Fuß so breit wie der Inhalt neben der Bildlaufleiste.
        void Align() { var m = new Thickness(0, 0, Math.Max(0, body.ActualWidth - body.ViewportWidth), 0); header.Margin = m; footer.Margin = m; }
        body.ScrollChanged += (_, _) => { _scroll = body.VerticalOffset; Align(); };
        body.SizeChanged += (_, _) => Align();

        Grid.SetRow(header, 0); Grid.SetRow(body, 1); Grid.SetRow(footer, 2);
        root.Children.Add(header); root.Children.Add(body); root.Children.Add(footer);
        Content = root;

        // Scrollposition behalten, wenn durch einen Klick neu aufgebaut wird.
        var keep = _scroll;
        Dispatcher.BeginInvoke(() => body.ScrollToVerticalOffset(keep), DispatcherPriority.Loaded);
        _ = n;
    }

    private static Grid BuildHeader(DayViewModel vm, IReadOnlyList<TimeOnly> slots)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, slots.Count);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });

        var name = Cell(Palette.KeyHeader);
        name.Child = new StackPanel
        {
            Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            Children = { Text($"{vm.Bars.Count} Personen im Dienst", 13, bold: true, h: HorizontalAlignment.Left), Text("Klick auf eine Person simuliert ihren Ausfall", 10.5, opacity: 0.6, h: HorizontalAlignment.Left) },
        };
        Put(g, name, 0, 0);

        for (var i = 0; i < slots.Count; i++)
        {
            var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0, 0.5));
            if (slots[i].Minute == 0 || i == 0)
            {
                var span = slots[i].Minute == 0 && i + 1 < slots.Count ? 2 : 1;
                var label = Text(slots[i].ToString("HH\\:mm"), 11, bold: slots[i].Minute == 0, opacity: 0.85, h: HorizontalAlignment.Left);
                label.Margin = new Thickness(5, 0, 0, 0);
                c.Child = label;
                Grid.SetColumnSpan(c, span);
            }
            Put(g, c, 0, 1 + i, 1, Grid.GetColumnSpan(c));
            if (Grid.GetColumnSpan(c) == 2) i++;   // die zweite Spalte gehört zum Etikett
        }
        return g;
    }

    private static Grid BuildBody(DayViewModel vm, IReadOnlyList<TimeOnly> slots)
    {
        var cfg = vm.Config;
        var n = slots.Count;
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, n);

        var open = cfg.OpenFrom.ToTimeSpan().TotalMinutes;
        var r = 0;
        string? section = null;
        var zebra = false;

        foreach (var bar in vm.Bars)
        {
            if (bar.Section != section)
            {
                section = bar.Section;
                zebra = false;
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SectionH) });
                var count = vm.Bars.Count(b => b.Section == section);
                var head = Cell(Palette.KeySection, new Thickness(0, 0, 0, 0.5));
                var inner = new DockPanel();
                var stripe = new Border { Width = 5, Background = Palette.DeptBrush(bar.SectionIndex) };
                DockPanel.SetDock(stripe, Dock.Left);
                inner.Children.Add(stripe);
                var label = Text(section, 12.5, bold: true, h: HorizontalAlignment.Left);
                label.Margin = new Thickness(12, 0, 0, 0);
                var cnt = Text($"{count} {(count == 1 ? "Person" : "Personen")}", 11, opacity: 0.65, h: HorizontalAlignment.Right);
                cnt.Margin = new Thickness(0, 0, 12, 0);
                DockPanel.SetDock(cnt, Dock.Right);
                inner.Children.Add(cnt);
                inner.Children.Add(label);
                head.Child = inner;
                Put(g, head, r, 0, 1, n + 1);
                r++;
            }

            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });

            // Zeilenhintergrund über die ganze Breite
            var strip = Cell(Palette.KeyCell);
            if (zebra) strip.Background = Palette.Zebra;
            Put(g, strip, r, 0, 1, n + 1);

            Put(g, NameCell(bar), r, 0);

            // Balken
            var start = bar.Entry.Start!.Value.ToTimeSpan().TotalMinutes;
            var end = bar.Entry.End!.Value > bar.Entry.Start!.Value ? bar.Entry.End!.Value.ToTimeSpan().TotalMinutes : 24 * 60;
            var first = Math.Clamp((int)Math.Floor((start - open) / 30), 0, n - 1);
            var last = Math.Clamp((int)Math.Ceiling((end - open) / 30), first + 1, n);

            var shape = new Border
            {
                Margin = new Thickness(2, 5, 2, 5), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1.5),
                Background = Palette.For(bar.Entry, cfg), Cursor = Cursors.Hand, ToolTip = bar.Tip,
                BorderBrush = bar.Failing ? Palette.Violation : Brushes.Transparent,
                Opacity = bar.Failing ? 0.38 : 1,
            };
            var label2 = new TextBlock
            {
                Text = $"{bar.Text}   ·   {bar.Hours}", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextDecorations = bar.Failing ? TextDecorations.Strikethrough : null,
            };
            shape.Child = label2;
            var captured = bar;
            shape.MouseLeftButtonUp += (_, _) => captured.Failing = !captured.Failing;
            Put(g, shape, r, 1 + first, 1, last - first);

            r++;
            zebra = !zebra;
        }

        if (r == 0)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(120) });
            var empty = Text(vm.IsClosed ? "Ruhetag – heute ist nicht geöffnet." : "Für diesen Tag ist noch niemand eingeplant.", 13, opacity: 0.65);
            Put(g, empty, 0, 0, 1, n + 1);
            r = 1;
        }

        // Stundenlinien über alle Zeilen
        for (var i = 0; i < n; i++)
        {
            if (slots[i].Minute != 0) continue;
            var line = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0.3, IsHitTestVisible = false };
            line.SetResourceReference(Border.BackgroundProperty, Palette.KeyGrid);
            Put(g, line, 0, 1 + i, r, 1);
        }

        AddNowLine(g, vm, slots, r);
        return g;
    }

    /// <summary>Rote Linie für die aktuelle Uhrzeit, wenn der gezeigte Tag heute ist.</summary>
    private static void AddNowLine(Grid g, DayViewModel vm, IReadOnlyList<TimeOnly> slots, int rows)
    {
        if (!vm.IsToday) return;
        var now = DateTime.Now.TimeOfDay;
        var open = vm.Config.OpenFrom.ToTimeSpan();
        var minutes = (now - open).TotalMinutes;
        if (minutes < 0 || minutes >= slots.Count * 30) return;

        var idx = (int)(minutes / 30);
        var frac = Math.Clamp(minutes / 30 - idx, 0.02, 0.98);
        var host = new Grid { IsHitTestVisible = false };
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(frac, GridUnitType.Star) });
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - frac, GridUnitType.Star) });
        host.Children.Add(new Border { Width = 2, HorizontalAlignment = HorizontalAlignment.Right, Background = Palette.Violation, ToolTip = $"Jetzt {DateTime.Now:HH:mm}" });
        Put(g, host, 0, 1 + idx, rows, 1);
    }

    private static UIElement NameCell(DayBar bar)
    {
        var b = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = bar.Tip };
        var cap = bar;
        b.MouseLeftButtonUp += (_, _) => cap.Failing = !cap.Failing;

        var circle = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Palette.DeptBrush(bar.SectionIndex), Margin = new Thickness(12, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = bar.Initial, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock
        {
            Text = bar.Name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis,
            TextDecorations = bar.Failing ? TextDecorations.Strikethrough : null, Opacity = bar.Failing ? 0.5 : 1,
        };
        row.Children.Add(name);
        if (bar.HasCash) row.Children.Add(Pill("K", OkSoft, "Kann Kasse"));
        if (bar.HasClose) row.Children.Add(Pill("A", Frozen("#664C8DFF"), "Kann Kassenabschluss"));
        if (bar.Failing) row.Children.Add(new Wpf.Ui.Controls.SymbolIcon
        {
            Symbol = Wpf.Ui.Controls.SymbolRegular.PersonProhibited24, FontSize = 15, Foreground = Palette.Violation, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Fällt in der Simulation aus",
        });

        var dock = new DockPanel();
        DockPanel.SetDock(circle, Dock.Left);
        dock.Children.Add(circle);
        dock.Children.Add(row);
        b.Child = dock;
        return b;
    }

    private static Grid BuildFooter(DayViewModel vm, IReadOnlyList<TimeOnly> slots)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, slots.Count);
        var min = vm.Min;
        var rows = vm.CashPresent is null ? 2 : 3;
        for (var i = 0; i < rows; i++) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(FooterH) });

        var topLine = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top };
        topLine.SetResourceReference(Border.BackgroundProperty, Palette.KeyGrid);
        Put(g, topLine, 0, 0, 1, slots.Count + 1);

        void Label(int row, string title, string sub)
        {
            var c = Cell(Palette.KeyHeader);
            c.Child = new StackPanel
            {
                Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Orientation = Orientation.Horizontal,
                Children = { Text(title, 12.5, bold: true), Text("  " + sub, 10.5, opacity: 0.6) },
            };
            Put(g, c, row, 0);
        }

        Label(0, "Anwesend", "Verkaufskräfte");
        Label(1, "Mindestbesetzung", min > 0 ? $"{min} je Halbstunde" : "Ruhetag");
        if (vm.CashPresent is not null) Label(2, "Kasse", "besetzt?");

        for (var i = 0; i < slots.Count; i++)
        {
            var count = i < vm.Counts.Length ? vm.Counts[i] : 0;

            var a = Cell(Palette.KeyHeader);
            a.Background = min <= 0 ? NeutralSoft : count < min ? ErrorSoft : OkSoft;
            a.Child = Text(count.ToString(), 12.5, bold: true);
            a.ToolTip = $"{slots[i]:HH\\:mm}: {count} anwesend" + (min > 0 ? $" (Minimum {min})" : "");
            Put(g, a, 0, 1 + i);

            var m = Cell(Palette.KeyHeader);
            m.Child = Text(min.ToString(), 11, opacity: 0.6);
            Put(g, m, 1, 1 + i);

            if (vm.CashPresent is { } cash)
            {
                var ok = i < cash.Length && cash[i];
                var c = Cell(Palette.KeyHeader);
                c.Background = min <= 0 ? NeutralSoft : ok ? OkSoft : ErrorSoft;
                c.Child = Text(ok ? "✓" : min <= 0 ? "" : "✗", 12, bold: true);
                c.ToolTip = ok ? "Jemand mit Kassen-Fähigkeit ist da" : "Niemand mit Kassen-Fähigkeit";
                Put(g, c, 2, 1 + i);
            }
        }
        return g;
    }
}
