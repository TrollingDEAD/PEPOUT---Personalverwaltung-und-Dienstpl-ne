using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Personen × Wochentage mit Ist-Stunden. Klick auf einen Tag öffnet rechts den Editor für die Buchungen.</summary>
public class TimeGrid : UserControl
{
    private const double NameW = 240, SumW = 150, DeltaW = 80, RowH = 46, SectionH = 28;
    private TimeTrackingViewModel? _vm;
    private double _scroll;

    public TimeGrid()
    {
        DataContextChanged += (_, e) => { Unhook(); _vm = e.NewValue as TimeTrackingViewModel; Hook(); Rebuild(); };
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
        for (var i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 92 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SumW) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DeltaW) });
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;

        var root = new Grid { SnapsToDevicePixels = true };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = BuildHeader(vm);
        var body = new ScrollViewer { Content = BuildBody(vm), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        void Align() { header.Margin = new Thickness(0, 0, Math.Max(0, body.ActualWidth - body.ViewportWidth), 0); }
        body.ScrollChanged += (_, _) => { _scroll = body.VerticalOffset; Align(); };
        body.SizeChanged += (_, _) => Align();

        Grid.SetRow(header, 0); Grid.SetRow(body, 1);
        root.Children.Add(header); root.Children.Add(body);
        Content = root;

        var keep = _scroll;
        Dispatcher.BeginInvoke(() => body.ScrollToVerticalOffset(keep), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static Grid BuildHeader(TimeTrackingViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        var name = Cell(Palette.KeyHeader);
        var t = Text(vm.Title, 13, bold: true, h: HorizontalAlignment.Left);
        t.Margin = new Thickness(14, 0, 0, 0);
        name.Child = t;
        Put(g, name, 0, 0);
        var today = DateOnly.FromDateTime(DateTime.Today);
        for (var d = 0; d < 7; d++)
        {
            var date = vm.Monday.AddDays(d);
            var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0.5));
            if (date == today) c.Background = Palette.AccentTint(0.22);
            else if (d >= 5) c.Background = Palette.WeekendTint;
            c.Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { Text(vm.DayHeads[d], 12.5, bold: true), Text(date.ToString("dd.MM."), 10.5, opacity: 0.6) },
            };
            Put(g, c, 0, 1 + d);
        }
        var sum = Cell(Palette.KeyHeader);
        sum.Child = Text("Ist / Plan", 12, bold: true);
        Put(g, sum, 0, 8);
        var diff = Cell(Palette.KeyHeader);
        diff.Child = Text("±", 12, bold: true);
        Put(g, diff, 0, 9);
        return g;
    }

    private Grid BuildBody(TimeTrackingViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
        var r = 0;
        string? section = null;

        foreach (var row in vm.Rows)
        {
            if (row.Section != section)
            {
                section = row.Section;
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
                Put(g, head, r, 0, 1, 10);
                r++;
            }

            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });
            var strip = Cell(Palette.KeyCell);
            Put(g, strip, r, 0, 1, 10);

            var circle = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Palette.DeptBrush(row.SectionIndex), Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = row.Initial, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(Text(row.Title, 13, h: HorizontalAlignment.Left));
            texts.Children.Add(Text(row.SubText, 10.5, opacity: 0.6, h: HorizontalAlignment.Left));
            var dock = new DockPanel();
            DockPanel.SetDock(circle, Dock.Left);
            dock.Children.Add(circle);
            dock.Children.Add(texts);
            Put(g, new Border { Child = dock }, r, 0);

            for (var d = 0; d < 7; d++)
            {
                var cell = row.Cells[d];
                var selected = vm.Selected == cell;
                var wrap = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand };
                if (d >= 5) wrap.Background = Palette.WeekendTint;
                var chip = new Border
                {
                    Margin = new Thickness(3), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(selected ? 2 : 1),
                    Background = cell.Background, Opacity = cell.Opacity, ToolTip = cell.Tip.Length == 0 ? null : cell.Tip,
                };
                if (selected) chip.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
                else chip.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
                chip.Child = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { Text(cell.Main, 12.5, bold: true), Text(cell.Sub, 10, opacity: 0.7) },
                };
                wrap.Child = chip;
                var captured = cell;
                wrap.MouseLeftButtonUp += (_, _) => vm.Select(captured);
                Put(g, wrap, r, 1 + d);
            }

            var sum = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sum.Children.Add(Text(row.ActualText == "" && row.PlanText == "" ? "" : $"{(row.ActualText == "" ? "0,0" : row.ActualText)} / {(row.PlanText == "" ? "0,0" : row.PlanText)}", 12.5, bold: true));
            if (row.OpenDays > 0) sum.Children.Add(Text($"{row.OpenDays} offen", 10.5, opacity: 0.65));
            Put(g, sum, r, 8);

            if (row.DeltaText != "")
            {
                var chip = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                chip.Children.Add(new Border { CornerRadius = new CornerRadius(10), Opacity = 0.25, Background = row.DeltaBrush });
                chip.Children.Add(new TextBlock { Text = row.DeltaText, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, 2, 9, 2) });
                Put(g, chip, r, 9);
            }
            r++;
        }

        if (r == 0)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(100) });
            Put(g, Text("Noch keine Mitarbeiter – unter „Mitarbeiter“ anlegen oder einen Plan importieren.", 13, opacity: 0.65), 0, 0, 1, 10);
        }
        return g;
    }
}
