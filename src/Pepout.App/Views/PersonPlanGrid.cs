using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Wochen untereinander, Wochentage nebeneinander: der Plan einer Person auf einen Blick.</summary>
public class PersonPlanGrid : UserControl
{
    private const double LabelW = 130, SumW = 130, DeltaW = 80, RowH = 62;
    private PersonPlanViewModel? _vm;

    public PersonPlanGrid()
    {
        DataContextChanged += (_, e) => { Unhook(); _vm = e.NewValue as PersonPlanViewModel; Hook(); Rebuild(); };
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

    private static void Put(Grid g, UIElement e, int row, int col)
    {
        Grid.SetRow(e, row); Grid.SetColumn(e, col);
        g.Children.Add(e);
    }

    private static TextBlock Text(string text, double size = 12, bool bold = false, double opacity = 1, HorizontalAlignment h = HorizontalAlignment.Center) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Opacity = opacity,
        HorizontalAlignment = h, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static void Columns(Grid g)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelW) });
        for (var i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 90 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SumW) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DeltaW) });
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;
        if (vm.Weeks.Count == 0)
        {
            Content = new TextBlock { Text = "Keine Person gewählt.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.65, FontSize = 13 };
            return;
        }

        var root = new Grid { SnapsToDevicePixels = true };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = BuildHeader(vm);
        var body = new ScrollViewer { Content = BuildBody(vm), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        void Align() { header.Margin = new Thickness(0, 0, Math.Max(0, body.ActualWidth - body.ViewportWidth), 0); }
        body.ScrollChanged += (_, _) => Align();
        body.SizeChanged += (_, _) => Align();

        Grid.SetRow(header, 0); Grid.SetRow(body, 1);
        root.Children.Add(header); root.Children.Add(body);
        Content = root;
    }

    private static Grid BuildHeader(PersonPlanViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        Put(g, Cell(Palette.KeyHeader), 0, 0);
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

    private static Grid BuildBody(PersonPlanViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var r = 0;

        foreach (var week in vm.Weeks)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });
            Put(g, Cell(Palette.KeyCell), r, 0);
            for (var c = 0; c < 9; c++) if (c > 0) { }

            var label = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Diese Woche im Wochenplan öffnen" };
            label.Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0),
                Children = { Text(week.Label, 13, bold: true, h: HorizontalAlignment.Left), Text(week.Range, 10.5, opacity: 0.6, h: HorizontalAlignment.Left) },
            };
            var captured = week;
            label.MouseLeftButtonUp += (_, _) => vm.OpenInPlanCommand.Execute(captured);
            Put(g, label, r, 0);

            for (var d = 0; d < 7; d++)
            {
                var day = week.Days[d];
                var outer = new Border { BorderThickness = new Thickness(0, 0, 0.5, 0.5) };
                outer.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
                if (day.Date == today) outer.Background = Palette.AccentTint(0.12);
                else if (d >= 5) outer.Background = Palette.WeekendTint;

                var inner = new Border { Margin = new Thickness(3), CornerRadius = new CornerRadius(6), Background = day.Background };
                var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                panel.Children.Add(Text(day.Text, 13, bold: true));
                if (day.Hours != "") panel.Children.Add(Text(day.Hours, 10.5, opacity: 0.65));
                inner.Child = panel;

                // Datum klein in der Ecke, Feiertage markiert
                var grid = new Grid();
                grid.Children.Add(inner);
                var dateText = new TextBlock
                {
                    Text = day.Date.ToString("dd.MM."), FontSize = 9.5, Opacity = day.IsHoliday ? 1 : 0.5, Margin = new Thickness(7, 5, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                };
                if (day.IsHoliday) dateText.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
                grid.Children.Add(dateText);
                if (day.IsHoliday) grid.ToolTip = day.HolidayName;
                outer.Child = grid;
                Put(g, outer, r, 1 + d);
            }

            Put(g, Text(week.SumText, 12.5, bold: true), r, 8);
            if (week.DeltaText != "")
            {
                var chip = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                chip.Children.Add(new Border { CornerRadius = new CornerRadius(10), Opacity = 0.25, Background = week.DeltaBrush });
                chip.Children.Add(new TextBlock { Text = week.DeltaText, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, 2, 9, 2) });
                Put(g, chip, r, 9);
            }
            r++;
        }
        return g;
    }
}
