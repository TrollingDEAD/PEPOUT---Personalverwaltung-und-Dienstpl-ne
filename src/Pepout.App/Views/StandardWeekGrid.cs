using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Standardwoche: Personen × Wochentage mit editierbaren Schichtfeldern, Stunden je Person und Besetzung je Tag.</summary>
public class StandardWeekGrid : UserControl
{
    private const double NameW = 250, SumW = 130, DeltaW = 84, RowH = 38, SectionH = 30;
    private StandardWeeksViewModel? _vm;
    private double _scroll;

    public StandardWeekGrid()
    {
        DataContextChanged += (_, e) => { Unhook(); _vm = e.NewValue as StandardWeeksViewModel; Hook(); Rebuild(); };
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

    // Spalten: Name | 7 Tage | Summe | Differenz
    private static void Columns(Grid g)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameW) });
        for (var i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 96 });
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

    private static Grid BuildHeader(StandardWeeksViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });

        var name = Cell(Palette.KeyHeader);
        var t = Text($"Woche {vm.Variant}", 14, bold: true, h: HorizontalAlignment.Left);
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

        var sum = Cell(Palette.KeyHeader);
        sum.Child = Text("Std / Soll", 12, bold: true);
        Put(g, sum, 0, 8);
        var diff = Cell(Palette.KeyHeader);
        diff.Child = Text("±", 12, bold: true);
        Put(g, diff, 0, 9);
        return g;
    }

    private static Grid BuildBody(StandardWeeksViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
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
                var label = Text(section, 12.5, bold: true, h: HorizontalAlignment.Left);
                label.Margin = new Thickness(12, 0, 0, 0);
                inner.Children.Add(label);
                head.Child = inner;
                Put(g, head, r, 0, 1, 10);
                r++;
            }

            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });
            var strip = Cell(Palette.KeyCell);
            if (zebra) strip.Background = Palette.Zebra;
            Put(g, strip, r, 0, 1, 10);

            // Name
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
            Put(g, new Border { Child = dock, Background = Brushes.Transparent }, r, 0);

            // Tage
            for (var d = 0; d < 7; d++)
            {
                var cell = row.Cells[d];
                var outer = new Border { BorderThickness = new Thickness(0, 0, 0.5, 0) };
                outer.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
                if (d >= 5) outer.Background = Palette.WeekendTint;

                var inner = new Border { Margin = new Thickness(3), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6) };
                inner.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
                inner.SetBinding(Border.BackgroundProperty, new Binding(nameof(StdCell.Background)) { Source = cell });

                var cg = new Grid();
                cg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                cg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                var box = Editor(new Binding(nameof(StdCell.Text)) { Source = cell, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
                var hours = new TextBlock { FontSize = 11, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
                hours.SetBinding(TextBlock.TextProperty, new Binding(nameof(StdCell.HoursText)) { Source = cell });
                Grid.SetColumn(hours, 1);
                cg.Children.Add(box);
                cg.Children.Add(hours);
                inner.Child = cg;
                outer.Child = inner;
                Put(g, outer, r, 1 + d);
            }

            // Summe mit Balken
            var sumPanel = new Grid { VerticalAlignment = VerticalAlignment.Center };
            sumPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sumPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var sumText = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
            sumText.SetBinding(TextBlock.TextProperty, new Binding(nameof(StdRow.SumText)) { Source = row });
            sumPanel.Children.Add(sumText);
            if (row.Employee.WeeklyHours > 0)
            {
                var bar = new ProgressBar { Height = 4, Margin = new Thickness(14, 4, 14, 0), Minimum = 0, IsHitTestVisible = false };
                bar.SetBinding(RangeBase.ValueProperty, new Binding(nameof(StdRow.HoursValue)) { Source = row });
                bar.SetBinding(RangeBase.MaximumProperty, new Binding(nameof(StdRow.SollValue)) { Source = row });
                bar.SetBinding(Control.ForegroundProperty, new Binding(nameof(StdRow.HoursBrush)) { Source = row });
                Grid.SetRow(bar, 1);
                sumPanel.Children.Add(bar);
            }
            Put(g, sumPanel, r, 8);

            // Differenz als Kapsel
            var chip = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var back = new Border { CornerRadius = new CornerRadius(10), Opacity = 0.25 };
            back.SetBinding(Border.BackgroundProperty, new Binding(nameof(StdRow.HoursBrush)) { Source = row });
            var delta = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, 2, 9, 2) };
            delta.SetBinding(TextBlock.TextProperty, new Binding(nameof(StdRow.DeltaText)) { Source = row });
            chip.Children.Add(back);
            chip.Children.Add(delta);
            Put(g, chip, r, 9);

            r++;
            zebra = !zebra;
        }

        if (r == 0)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(100) });
            Put(g, Text("Noch keine Mitarbeiter – unter „Mitarbeiter“ anlegen oder einen Plan importieren.", 13, opacity: 0.65), 0, 0, 1, 10);
        }
        return g;
    }

    private static Grid BuildFooter(StandardWeeksViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
        for (var i = 0; i < 3; i++) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });

        var top = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top };
        top.SetResourceReference(Border.BackgroundProperty, Palette.KeyGrid);
        Put(g, top, 0, 0, 1, 10);

        var labels = new[] { ("Früh", "Beginn vor " + vm.Config.EarlyBefore.ToString("HH\\:mm")), ("Mittel", "dazwischen"), ("Spät", "Ende ab " + vm.Config.LateFrom.ToString("HH\\:mm")) };
        var props = new[] { nameof(CoverageCell.Early), nameof(CoverageCell.Mid), nameof(CoverageCell.Late) };

        for (var i = 0; i < 3; i++)
        {
            var label = Cell(Palette.KeyHeader);
            label.Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                Children = { Text(labels[i].Item1, 12.5, bold: true), Text("  " + labels[i].Item2, 10.5, opacity: 0.6) },
            };
            Put(g, label, i, 0);

            for (var d = 0; d < 7; d++)
            {
                var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0));
                var tb = Text("", 12, bold: true);
                tb.SetBinding(TextBlock.TextProperty, new Binding(props[i]) { Source = vm.Coverage[d] });
                c.Child = tb;
                Put(g, c, i, 1 + d);
            }
            Put(g, Cell(Palette.KeyHeader), i, 8, 1, 2);
        }
        return g;
    }

    private static TextBox Editor(Binding binding)
    {
        var tb = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center };
        tb.SetResourceReference(StyleProperty, "GridCellEditor");
        tb.SetBinding(TextBox.TextProperty, binding);
        tb.GotKeyboardFocus += (_, _) => tb.SelectAll();
        tb.PreviewKeyDown += (_, e) =>
        {
            var dir = e.Key switch
            {
                Key.Enter or Key.Down => FocusNavigationDirection.Down,
                Key.Up => FocusNavigationDirection.Up,
                Key.Left when tb.CaretIndex == 0 || tb.SelectionLength == tb.Text.Length => FocusNavigationDirection.Left,
                Key.Right when tb.CaretIndex == tb.Text.Length || tb.SelectionLength == tb.Text.Length => FocusNavigationDirection.Right,
                _ => (FocusNavigationDirection?)null,
            };
            if (dir is null) return;
            tb.MoveFocus(new TraversalRequest(dir.Value));
            e.Handled = true;
        };
        return tb;
    }
}
