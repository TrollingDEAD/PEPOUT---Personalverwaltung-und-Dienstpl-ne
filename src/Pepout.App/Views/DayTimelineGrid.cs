using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Pepout.App.ViewModels;
using Pepout.Core.Planning;

namespace Pepout.App.Views;

/// <summary>Zeitstrahl eines Tages: Balken je Person, darunter Anwesenheit gegen Mindestbesetzung.</summary>
public class DayTimelineGrid : UserControl
{
    private const double NameW = 210, FailW = 70, SlotW = 38, RowH = 30;
    private DayViewModel? _vm;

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

    private static Border Cell(string bgKey)
    {
        var b = new Border { BorderThickness = new Thickness(0.5) };
        b.SetResourceReference(Border.BackgroundProperty, bgKey);
        b.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
        return b;
    }

    private static void Put(Grid g, UIElement e, int row, int col, int colSpan = 1)
    {
        Grid.SetRow(e, row); Grid.SetColumn(e, col); Grid.SetColumnSpan(e, colSpan);
        g.Children.Add(e);
    }

    private static TextBlock Label(string text, bool bold = false, bool left = false, double size = 12) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center,
        Margin = left ? new Thickness(8, 0, 4, 0) : new Thickness(0), TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;
        var cfg = vm.Config;
        var slots = SlotCoverage.Slots(cfg);
        var open = cfg.OpenFrom.ToTimeSpan().TotalMinutes;

        var g = new Grid { SnapsToDevicePixels = true };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameW) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FailW) });
        foreach (var _ in slots) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SlotW) });
        var rows = vm.Bars.Count;
        for (var i = 0; i < rows + 3; i++) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });

        // Kopf: Uhrzeit alle zwei Halbstunden
        var head = Cell(Palette.KeyHeader); head.Child = Label("Person", bold: true, left: true); Put(g, head, 0, 0);
        var failHead = Cell(Palette.KeyHeader); failHead.Child = Label("Ausfall", bold: true, size: 11); Put(g, failHead, 0, 1);
        failHead.ToolTip = "Ankreuzen, um den Ausfall zu simulieren: Besetzung und Lücken werden sofort neu berechnet.";
        for (var i = 0; i < slots.Count; i++)
        {
            var c = Cell(Palette.KeyHeader);
            if (i % 2 == 0 || slots[i].Minute == 0) c.Child = Label(slots[i].ToString("HH\\:mm"), size: 10);
            Put(g, c, 0, 2 + i);
        }

        for (var r = 0; r < rows; r++)
        {
            var bar = vm.Bars[r];
            var name = Cell(Palette.KeyCell); name.Child = Label(bar.Name, left: true); Put(g, name, 1 + r, 0);

            var failCell = Cell(Palette.KeyCell);
            var box = new CheckBox { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
            box.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
                new Binding(nameof(DayBar.Failing)) { Source = bar, Mode = BindingMode.TwoWay });
            failCell.Child = box;
            Put(g, failCell, 1 + r, 1);

            for (var i = 0; i < slots.Count; i++) Put(g, Cell(Palette.KeyCell), 1 + r, 2 + i);

            var start = bar.Entry.Start!.Value.ToTimeSpan().TotalMinutes;
            var end = bar.Entry.End!.Value > bar.Entry.Start!.Value ? bar.Entry.End!.Value.ToTimeSpan().TotalMinutes : 24 * 60;
            var first = Math.Clamp((int)Math.Floor((start - open) / 30), 0, slots.Count - 1);
            var last = Math.Clamp((int)Math.Ceiling((end - open) / 30), first + 1, slots.Count);
            var shape = new Border
            {
                Margin = new Thickness(1, 3, 1, 3), CornerRadius = new CornerRadius(4),
                Background = Palette.For(bar.Entry, cfg), BorderThickness = new Thickness(1),
                Child = Label(bar.Text, size: 11),
            };
            shape.SetBinding(UIElement.OpacityProperty, new Binding(nameof(DayBar.Failing))
                { Source = bar, Converter = new FailingOpacity() });
            shape.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
            Put(g, shape, 1 + r, 2 + first, last - first);
        }

        // Anwesenheit gegen Mindestbesetzung
        var present = Cell(Palette.KeyHeader); present.Child = Label("Anwesend", bold: true, left: true); Put(g, present, 1 + rows, 0);
        var minLabel = Cell(Palette.KeyHeader); minLabel.Child = Label($"Min. {vm.Min}", size: 11); Put(g, minLabel, 1 + rows, 1);
        var minRow = Cell(Palette.KeyHeader); minRow.Child = Label("Mindestbesetzung", bold: true, left: true); Put(g, minRow, 2 + rows, 0);
        Put(g, Cell(Palette.KeyHeader), 2 + rows, 1);
        for (var i = 0; i < slots.Count; i++)
        {
            var n = i < vm.Counts.Length ? vm.Counts[i] : 0;
            var c = Cell(Palette.KeyHeader);
            c.Child = Label(n.ToString(), bold: true);
            if (vm.Min > 0) c.Background = n < vm.Min ? Palette.Error : Palette.Ok;
            Put(g, c, 1 + rows, 2 + i);

            var m = Cell(Palette.KeyHeader);
            m.Child = Label(vm.Min.ToString(), size: 11);
            Put(g, m, 2 + rows, 2 + i);
        }
        Content = g;
    }

    private sealed class FailingOpacity : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            value is true ? 0.3 : 1.0;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
