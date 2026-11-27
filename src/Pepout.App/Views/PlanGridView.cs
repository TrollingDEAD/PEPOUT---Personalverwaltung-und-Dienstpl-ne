using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>
/// Wochenraster. Bearbeitungsansicht: volle Breite mit Pause, Std, Σ, Soll, ±, Hinweisen und Besetzung.
/// Druckansicht ("Aushang"): nur Name, Tage und Hinweise – ohne Rechenwerte und Warnungen, immer hell.
/// </summary>
public class PlanGridView : UserControl
{
    private const double RowH = 28, PrintRowH = 32;

    public bool IsPrint { get; set; }

    private PlanViewModel? _vm;
    private readonly Dictionary<(int Employee, int Day), TextBox> _boxes = [];

    /// <summary>Springt zur Zelle (Person × Tag); fehlt eine Angabe, wird die erste passende Zelle genommen.</summary>
    public void FocusEmployeeDay(int? employeeId, DateOnly? date)
    {
        var match = _boxes
            .Where(kv => (employeeId is null || kv.Key.Employee == employeeId) && (date is null || kv.Key.Day == date.Value.DayNumber))
            .OrderBy(kv => kv.Key.Day).Select(kv => kv.Value).FirstOrDefault();
        if (match is null) return;
        match.BringIntoView();
        match.Focus();
        match.SelectAll();
    }

    public PlanGridView()
    {
        DataContextChanged += (_, e) =>
        {
            Unhook();
            _vm = e.NewValue as PlanViewModel;
            Hook();
            Rebuild();
        };
        // Tab-Wechsel entlädt das Control: beim erneuten Anzeigen wieder anmelden und neu aufbauen.
        Loaded += (_, _) => { Hook(); Rebuild(); };
        Unloaded += (_, _) => Unhook();
    }

    private void Hook()
    {
        if (_vm is null) return;
        _vm.RowsRebuilt -= Rebuild;
        _vm.RowsRebuilt += Rebuild;
    }

    private void Unhook()
    {
        if (_vm is not null) _vm.RowsRebuilt -= Rebuild;
    }

    /// <summary>Für den Druck: helle Farben unabhängig vom aktuellen Theme.</summary>
    private void ApplyPrintTheme()
    {
        Foreground = Brushes.Black;
        Resources[Palette.KeyGrid] = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80));
        Resources[Palette.KeyHeader] = new SolidColorBrush(Color.FromRgb(0xE3, 0xE8, 0xEE));
        Resources[Palette.KeySection] = new SolidColorBrush(Color.FromRgb(0xC9, 0xD3, 0xDF));
        Resources[Palette.KeyCell] = Brushes.White;
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        if (IsPrint) ApplyPrintTheme();
        Content = IsPrint ? BuildPosting(_vm) : BuildEditor(_vm);
    }

    // ------------------------------------------------------------------ Bearbeitung

    private Grid BuildEditor(PlanViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        _boxes.Clear();

        // Spalten: Name | 7 × (Schicht, Pause, Std) | Σ Std | Soll | ± | Hinweise
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 170 });
        for (var i = 0; i < 7; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star), MinWidth = 92 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        }
        const int cSum = 22, cSoll = 23, cDelta = 24, cNote = 25, cols = 26;
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.4, GridUnitType.Star), MinWidth = 170 });

        void NewRow() => g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });

        NewRow(); NewRow(); NewRow();
        Put(g, Label(vm.Title, Palette.KeyHeader, bold: true, left: true), 0, 0, 3, 1);
        for (var i = 0; i < 7; i++)
        {
            Put(g, Label(vm.DayName(i), Palette.KeyHeader, bold: true), 0, 1 + i * 3, 1, 3);
            Put(g, Label(vm.DayDate(i), Palette.KeyHeader), 1, 1 + i * 3, 1, 3);
            Put(g, Label("Schicht", Palette.KeyHeader, small: true), 2, 1 + i * 3);
            Put(g, Label("Pause", Palette.KeyHeader, small: true), 2, 2 + i * 3);
            Put(g, Label("Std", Palette.KeyHeader, small: true), 2, 3 + i * 3);
        }
        Put(g, Label("Σ Std", Palette.KeyHeader, bold: true), 0, cSum, 3, 1);
        Put(g, Label("Soll", Palette.KeyHeader, bold: true), 0, cSoll, 3, 1);
        Put(g, Label("±", Palette.KeyHeader, bold: true), 0, cDelta, 3, 1);
        Put(g, Label("Hinweise", Palette.KeyHeader, bold: true), 0, cNote, 3, 1);
        var r = 3;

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
            for (var i = 0; i < 7; i++)
            {
                var cell = row.Cells[i];
                Put(g, EditorCell(cell), r, 1 + i * 3);
                Put(g, BoundLabel(cell, nameof(DayCell.PauseText), cell, tinted: true), r, 2 + i * 3);
                Put(g, BoundLabel(cell, nameof(DayCell.HoursText), cell, tinted: true), r, 3 + i * 3);
            }
            Put(g, BoundLabel(row, nameof(PlanRow.WeekHoursText), null, bold: true), r, cSum);
            Put(g, Label(row.SollText, Palette.KeyCell), r, cSoll);
            Put(g, BoundLabel(row, nameof(PlanRow.DeltaText), null), r, cDelta);
            Put(g, NoteCell(row), r, cNote);
            r++;
        }

        // Besetzung je Tag
        var summary = new (string Label, string Prop)[]
        {
            ("Früh VK", nameof(CoverageCell.Early)),
            ("Mittel VK", nameof(CoverageCell.Mid)),
            ("Spät VK", nameof(CoverageCell.Late)),
            ("Im Urlaub", nameof(CoverageCell.Vacation)),
        };
        foreach (var (label, prop) in summary)
        {
            NewRow();
            Put(g, Label(label, Palette.KeyHeader, bold: true, left: true), r, 0);
            for (var i = 0; i < 7; i++)
            {
                var b = (Border)Label("", Palette.KeyHeader, bold: true);
                ((TextBlock)b.Child).SetBinding(TextBlock.TextProperty, new Binding(prop) { Source = vm.Coverage[i] });
                Put(g, b, r, 1 + i * 3, 1, 3);
            }
            r++;
        }
        return g;
    }

    private static UIElement BoundLabel(object source, string prop, DayCell? tint, bool bold = false, bool tinted = false)
    {
        var b = Cell(Palette.KeyCell);
        if (tinted && tint is not null)
            b.SetBinding(Border.BackgroundProperty, new Binding(nameof(DayCell.Background)) { Source = tint });
        var tb = new TextBlock
        {
            FontSize = 12, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        tb.SetBinding(TextBlock.TextProperty, new Binding(prop) { Source = source });
        b.Child = tb;
        return b;
    }

    private UIElement EditorCell(DayCell cell)
    {
        var outer = Cell(Palette.KeyCell);
        var inner = new Border { Margin = new Thickness(1), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(3) };
        inner.SetBinding(Border.BackgroundProperty, new Binding(nameof(DayCell.Background)) { Source = cell });
        inner.SetBinding(Border.BorderBrushProperty, new Binding(nameof(DayCell.Border)) { Source = cell });
        inner.SetBinding(ToolTipProperty, new Binding(nameof(DayCell.Violation)) { Source = cell });
        var box = Editor(new Binding(nameof(DayCell.Text)) { Source = cell, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, center: true);
        _boxes[(cell.Row.Employee!.Id, cell.Date.DayNumber)] = box;
        inner.Child = box;
        outer.Child = inner;
        return outer;
    }

    private static UIElement NoteCell(PlanRow row)
    {
        var b = Cell(Palette.KeyCell);
        b.Child = Editor(new Binding(nameof(PlanRow.Note)) { Source = row, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, center: false);
        return b;
    }

    // ------------------------------------------------------------------ Aushang (Druck)

    private static Grid BuildPosting(PlanViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true, Background = Brushes.White };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.4, GridUnitType.Star), MinWidth = 230 });
        for (var i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 130 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3.6, GridUnitType.Star), MinWidth = 300 });
        const int cNote = 8, cols = 9;

        void NewRow(double h = PrintRowH) => g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(h) });

        NewRow(46);
        var title = new TextBlock
        {
            Text = $"Dienstplan   {vm.Title}", FontSize = 24, FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0),
        };
        Put(g, title, 0, 0, 1, cols);

        NewRow();
        Put(g, Label("Name", Palette.KeyHeader, bold: true, left: true, size: 15), 1, 0);
        for (var i = 0; i < 7; i++) Put(g, Label(vm.DayShort(i), Palette.KeyHeader, bold: true, size: 15), 1, 1 + i);
        Put(g, Label("Hinweise", Palette.KeyHeader, bold: true, left: true, size: 15), 1, cNote);
        var r = 2;

        foreach (var row in vm.Rows)
        {
            NewRow();
            if (row.IsHeader)
            {
                Put(g, Label(row.Title, Palette.KeySection, bold: true, left: true, size: 15), r, 0, 1, cols);
                r++;
                continue;
            }

            Put(g, Label(row.Title, Palette.KeyCell, left: true, size: 15), r, 0);
            for (var i = 0; i < 7; i++)
            {
                var cell = row.Cells[i];
                var b = Cell(Palette.KeyCell);
                b.SetBinding(Border.BackgroundProperty, new Binding(nameof(DayCell.Background)) { Source = cell });
                var tb = new TextBlock { FontSize = 15, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                tb.SetBinding(TextBlock.TextProperty, new Binding(nameof(DayCell.PostingText)) { Source = cell });
                b.Child = tb;
                Put(g, b, r, 1 + i);
            }
            Put(g, Label(row.Note, Palette.KeyCell, left: true, size: 14), r, cNote);
            r++;
        }

        // Legende
        NewRow(10);
        r++;
        NewRow();
        Put(g, Label("Legende", Palette.KeyHeader, bold: true, left: true, size: 14), r, 0);
        var legend = new (string Text, Brush Color)[]
        {
            ("Früh", Palette.Early), ("Mittel", Palette.Mid), ("Spät", Palette.Late), ("frei", Palette.Free),
            ("Urlaub", Palette.Vacation), ("Krank", Palette.Sick), ("Schule", Palette.School),
        };
        for (var i = 0; i < legend.Length; i++)
        {
            var b = (Border)Label(legend[i].Text, Palette.KeyCell, size: 14);
            b.Background = legend[i].Color;
            Put(g, b, r, 1 + i);
        }
        return g;
    }

    // ------------------------------------------------------------------ Bausteine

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

    private static UIElement Label(string text, string bgKey, bool bold = false, bool left = false, bool small = false, double size = 0)
    {
        var b = Cell(bgKey);
        b.Child = new TextBlock
        {
            Text = text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontSize = size > 0 ? size : small ? 11 : 12.5,
            Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = small ? 0.75 : 1,
        };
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
