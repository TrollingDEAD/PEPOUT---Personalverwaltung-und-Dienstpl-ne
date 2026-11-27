using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Wochenraster im Layout der bisherigen Tabelle. Im Druckmodus nur Text (immer hell), sonst editierbar.</summary>
public class PlanGridView : UserControl
{
    private const double NameW = 200, DayW = 120, HoursW = 54, SollW = 46, NoteW = 270, RowH = 28;

    public bool IsPrint { get; set; }

    private PlanViewModel? _vm;

    public PlanGridView()
    {
        DataContextChanged += (_, e) =>
        {
            if (_vm is not null) _vm.RowsRebuilt -= Rebuild;
            _vm = e.NewValue as PlanViewModel;
            if (_vm is not null) { _vm.RowsRebuilt += Rebuild; Rebuild(); }
        };
        Unloaded += (_, _) => { if (_vm is not null) _vm.RowsRebuilt -= Rebuild; };
    }

    /// <summary>Für den Druck: helle Farben unabhängig vom aktuellen Theme.</summary>
    private void ApplyPrintTheme()
    {
        Foreground = Brushes.Black;
        Resources[Palette.KeyGrid] = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A));
        Resources[Palette.KeyHeader] = new SolidColorBrush(Color.FromRgb(0xE3, 0xE8, 0xEE));
        Resources[Palette.KeySection] = new SolidColorBrush(Color.FromRgb(0xC9, 0xD3, 0xDF));
        Resources[Palette.KeyCell] = Brushes.White;
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        if (IsPrint) ApplyPrintTheme();
        var vm = _vm;
        var g = new Grid { SnapsToDevicePixels = true };

        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameW) });
        for (var i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DayW) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(HoursW) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SollW) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NoteW) });
        const int cHours = 8, cSoll = 9, cNote = 10, cols = 11;

        void NewRow() => g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });

        NewRow(); NewRow();
        Put(g, Label(vm.Title, Palette.KeyHeader, bold: true, left: true), 0, 0, 2, 1);
        for (var i = 0; i < 7; i++)
        {
            Put(g, Label(vm.DayName(i), Palette.KeyHeader, bold: true), 0, 1 + i);
            Put(g, Label(vm.DayDate(i), Palette.KeyHeader), 1, 1 + i);
        }
        Put(g, Label("Std", Palette.KeyHeader, bold: true), 0, cHours, 2, 1);
        Put(g, Label("Soll", Palette.KeyHeader, bold: true), 0, cSoll, 2, 1);
        Put(g, Label("Bemerkung", Palette.KeyHeader, bold: true), 0, cNote, 2, 1);
        var r = 2;

        foreach (var row in vm.Rows)
        {
            NewRow();
            if (row.IsHeader)
            {
                Put(g, Label(row.Title, Palette.KeySection, bold: true, left: true), r, 0, 1, cols);
                r++;
                continue;
            }

            Put(g, Label(row.Title, Palette.KeyCell, left: true), r, 0);
            for (var i = 0; i < 7; i++) Put(g, DayElement(row.Cells[i]), r, 1 + i);

            var hours = Label("", Palette.KeyCell);
            ((TextBlock)((Border)hours).Child).SetBinding(TextBlock.TextProperty, new Binding(nameof(PlanRow.WeekHoursText)) { Source = row });
            Put(g, hours, r, cHours);
            Put(g, Label(row.SollText, Palette.KeyCell), r, cSoll);
            Put(g, NoteElement(row), r, cNote);
            r++;
        }

        foreach (var early in new[] { true, false })
        {
            NewRow();
            Put(g, Label(early ? "Früh VK" : "Spät VK", Palette.KeyHeader, bold: true, left: true), r, 0);
            for (var i = 0; i < 7; i++)
            {
                var b = (Border)Label("", Palette.KeyHeader, bold: true);
                ((TextBlock)b.Child).SetBinding(TextBlock.TextProperty,
                    new Binding(early ? nameof(CoverageCell.Early) : nameof(CoverageCell.Late)) { Source = vm.Coverage[i] });
                Put(g, b, r, 1 + i);
            }
            r++;
        }

        Content = g;
    }

    private static void Put(Grid g, UIElement e, int row, int col, int rowSpan = 1, int colSpan = 1)
    {
        Grid.SetRow(e, row); Grid.SetColumn(e, col);
        Grid.SetRowSpan(e, rowSpan); Grid.SetColumnSpan(e, colSpan);
        g.Children.Add(e);
    }

    private static Border Cell(string bgKey)
    {
        var b = new Border { BorderThickness = new Thickness(0.5) };
        b.SetResourceReference(Border.BackgroundProperty, bgKey);
        b.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
        return b;
    }

    private static UIElement Label(string text, string bgKey, bool bold = false, bool left = false)
    {
        var b = Cell(bgKey);
        b.Child = new TextBlock
        {
            Text = text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, FontSize = 12.5,
            Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        return b;
    }

    private UIElement DayElement(DayCell cell)
    {
        var outer = Cell(Palette.KeyCell);
        var inner = new Border { Margin = new Thickness(1), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(3) };
        inner.SetBinding(Border.BackgroundProperty, new Binding(nameof(DayCell.Background)) { Source = cell });
        inner.SetBinding(Border.BorderBrushProperty, new Binding(nameof(DayCell.Border)) { Source = cell });
        inner.SetBinding(ToolTipProperty, new Binding(nameof(DayCell.Violation)) { Source = cell });
        outer.Child = inner;

        if (IsPrint)
        {
            var tb = new TextBlock { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            tb.SetBinding(TextBlock.TextProperty, new Binding(nameof(DayCell.Text)) { Source = cell });
            inner.Child = tb;
        }
        else
        {
            inner.Child = Editor(new Binding(nameof(DayCell.Text)) { Source = cell, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
                center: true);
        }
        return outer;
    }

    private UIElement NoteElement(PlanRow row)
    {
        var b = Cell(Palette.KeyCell);
        if (IsPrint)
        {
            var tb = new TextBlock { FontSize = 12.5, Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            tb.SetBinding(TextBlock.TextProperty, new Binding(nameof(PlanRow.Note)) { Source = row });
            b.Child = tb;
        }
        else
        {
            b.Child = Editor(new Binding(nameof(PlanRow.Note)) { Source = row, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
                center: false);
        }
        return b;
    }

    private static TextBox Editor(Binding binding, bool center)
    {
        var tb = new TextBox
        {
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left,
        };
        tb.SetResourceReference(StyleProperty, "GridCellEditor");
        tb.SetBinding(TextBox.TextProperty, binding);
        tb.GotKeyboardFocus += (_, _) => tb.SelectAll();
        tb.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            tb.MoveFocus(new TraversalRequest(FocusNavigationDirection.Down));
            e.Handled = true;
        };
        return tb;
    }
}
