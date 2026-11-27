using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Personen × Wochentage als anklickbare Wunsch-Kacheln. Linksklick schaltet weiter, Rechtsklick öffnet die Auswahl, Klick auf den Namen wählt die Person für die Zeiträume.</summary>
public class WishGrid : UserControl
{
    private const double NameW = 240, RowH = 36, SectionH = 28;
    private WishesViewModel? _vm;
    private double _scroll;

    public WishGrid()
    {
        DataContextChanged += (_, e) => { Unhook(); _vm = e.NewValue as WishesViewModel; Hook(); Rebuild(); };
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
        for (var i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 72 });
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;

        var root = new Grid { SnapsToDevicePixels = true };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = BuildHeader(vm);
        var body = new ScrollViewer { Content = BuildBody(vm), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var footer = BuildLegend();

        void Align() { var m = new Thickness(0, 0, Math.Max(0, body.ActualWidth - body.ViewportWidth), 0); header.Margin = m; }
        body.ScrollChanged += (_, _) => { _scroll = body.VerticalOffset; Align(); };
        body.SizeChanged += (_, _) => Align();

        Grid.SetRow(header, 0); Grid.SetRow(body, 1); Grid.SetRow(footer, 2);
        root.Children.Add(header); root.Children.Add(body); root.Children.Add(footer);
        Content = root;

        var keep = _scroll;
        Dispatcher.BeginInvoke(() => body.ScrollToVerticalOffset(keep), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static Grid BuildHeader(WishesViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        var name = Cell(Palette.KeyHeader);
        var t = Text("Feste Wunschtage", 13, bold: true, h: HorizontalAlignment.Left);
        t.Margin = new Thickness(14, 0, 0, 0);
        name.Child = t;
        Put(g, name, 0, 0);
        for (var d = 0; d < 7; d++)
        {
            var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0.5));
            if (d >= 5) c.Background = Palette.WeekendTint;
            c.Child = Text(vm.DayHeads[d], 12.5, bold: true);
            Put(g, c, 0, 1 + d);
        }
        return g;
    }

    private Grid BuildBody(WishesViewModel vm)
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
                Put(g, head, r, 0, 1, 8);
                r++;
            }

            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });

            // Hintergrund der Zeile: hebt die gewählte Person hervor
            var strip = Cell(Palette.KeyCell);
            strip.SetBinding(Border.BackgroundProperty, new Binding(nameof(WishRow.Highlight)) { Source = row });
            Put(g, strip, r, 0, 1, 8);

            var circle = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Palette.DeptBrush(row.SectionIndex), Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = row.Initial, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            var dock = new DockPanel();
            DockPanel.SetDock(circle, Dock.Left);
            dock.Children.Add(circle);
            dock.Children.Add(Text(row.Title, 13, h: HorizontalAlignment.Left));
            var nameCell = new Border { Child = dock, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Person wählen – rechts erscheinen ihre Zeiträume" };
            var captured = row;
            nameCell.MouseLeftButtonUp += (_, _) => vm.SelectedRow = captured;
            Put(g, nameCell, r, 0);

            for (var d = 0; d < 7; d++)
            {
                var cell = row.Cells[d];
                var wrap = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand };
                var chip = new Border { Margin = new Thickness(4, 4, 4, 4), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent };
                chip.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
                chip.SetBinding(Border.BackgroundProperty, new Binding(nameof(WishCell.Background)) { Source = cell });
                var label = Text("", 11.5, bold: true);
                label.SetBinding(TextBlock.TextProperty, new Binding(nameof(WishCell.ShortLabel)) { Source = cell });
                chip.Child = label;
                chip.SetBinding(ToolTipProperty, new Binding(nameof(WishCell.Label)) { Source = cell, TargetNullValue = null });
                wrap.Child = chip;
                wrap.MouseLeftButtonUp += (_, _) => { vm.SelectedRow = captured; cell.Cycle(); };
                wrap.ContextMenu = BuildMenu(cell);
                Put(g, wrap, r, 1 + d);
            }
            r++;
        }

        if (r == 0)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(100) });
            Put(g, Text("Noch keine Mitarbeiter – unter „Mitarbeiter“ anlegen oder einen Plan importieren.", 13, opacity: 0.65), 0, 0, 1, 8);
        }
        return g;
    }

    private static ContextMenu BuildMenu(WishCell cell)
    {
        var menu = new ContextMenu();
        foreach (var label in WishesViewModel.Labels)
        {
            var kind = WishesViewModel.FromLabel(label);
            var item = new MenuItem { Header = label == "" ? "kein Wunsch" : label };
            item.Click += (_, _) => cell.Set(kind);
            menu.Items.Add(item);
        }
        return menu;
    }

    private static UIElement BuildLegend()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 8, 14, 8) };
        void Item(Brush brush, string text)
        {
            panel.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Background = brush, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(new TextBlock { Text = text, FontSize = 11.5, Opacity = 0.75, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        Item(Palette.Free, "frei");
        Item(Palette.Early, "nur Früh");
        Item(Palette.Late, "nur Spät");
        Item(Palette.Error, "nicht verfügbar");
        panel.Children.Add(new TextBlock { Text = "Klick = nächster Wert · Rechtsklick = Auswahl", FontSize = 11.5, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center });
        var b = Cell(Palette.KeyHeader, new Thickness(0, 1, 0, 0));
        b.Child = panel;
        return b;
    }
}
