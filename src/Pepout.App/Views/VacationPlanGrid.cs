using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.App.Views;

/// <summary>Monatsübersicht: Personen × Tage mit Urlaub, Krankheit, Feiertagen und Sperren.</summary>
public class VacationPlanGrid : UserControl
{
    private const double NameW = 190, DayW = 28, StatW = 56, RowH = 26;
    private static readonly CultureInfo De = new("de-DE");
    private VacationViewModel? _vm;

    public VacationPlanGrid()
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

    private static Border Cell(Brush? bg = null, string? bgKey = null)
    {
        var b = new Border { BorderThickness = new Thickness(0.5) };
        if (bgKey is not null) b.SetResourceReference(Border.BackgroundProperty, bgKey); else if (bg is not null) b.Background = bg;
        b.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
        return b;
    }

    private static void Text(Border b, string text, bool bold = false, bool left = false, double size = 12)
    {
        b.Child = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = left ? new Thickness(8, 0, 4, 0) : new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
    }

    private static void Put(Grid g, UIElement e, int row, int col, int colSpan = 1)
    {
        Grid.SetRow(e, row); Grid.SetColumn(e, col); Grid.SetColumnSpan(e, colSpan);
        g.Children.Add(e);
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;
        var first = vm.Month;
        var count = DateTime.DaysInMonth(first.Year, first.Month);
        var days = Enumerable.Range(0, count).Select(i => first.AddDays(i)).ToList();

        var g = new Grid { SnapsToDevicePixels = true };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameW) });
        foreach (var _ in days) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DayW) });
        for (var i = 0; i < 3; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(StatW) });
        var cStat = 1 + count;

        var rows = vm.PlanRows.Count;
        for (var i = 0; i < rows + 4; i++) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });

        // Kopf: Tag und Wochentag
        var h1 = Cell(bgKey: Palette.KeyHeader); Text(h1, "Person", bold: true, left: true); Grid.SetRowSpan(h1, 2); Put(g, h1, 0, 0);
        for (var i = 0; i < count; i++)
        {
            var d = days[i];
            var off = d.DayOfWeek == DayOfWeek.Sunday || vm.Holidays.ContainsKey(d);
            var top = Cell(bgKey: Palette.KeyHeader); Text(top, d.Day.ToString(), bold: true);
            var bot = Cell(bgKey: Palette.KeyHeader); Text(bot, De.DateTimeFormat.GetShortestDayName(d.DayOfWeek), size: 11);
            if (off) { top.Background = Palette.Free; bot.Background = Palette.Free; }
            if (vm.Holidays.TryGetValue(d, out var holiday)) { top.ToolTip = holiday; bot.ToolTip = holiday; }
            Put(g, top, 0, 1 + i); Put(g, bot, 1, 1 + i);
        }
        foreach (var (title, idx) in new[] { ("Anspruch", 0), ("Genommen", 1), ("Rest", 2) })
        {
            var c = Cell(bgKey: Palette.KeyHeader); Text(c, title, bold: true, size: 11); Grid.SetRowSpan(c, 2); Put(g, c, 0, cStat + idx);
        }

        for (var r = 0; r < rows; r++)
        {
            var row = vm.PlanRows[r];
            var name = Cell(bgKey: Palette.KeyCell); Text(name, row.Employee.DisplayName, left: true);
            Put(g, name, 2 + r, 0);
            for (var i = 0; i < count; i++)
            {
                var d = days[i];
                var cell = Cell(bgKey: Palette.KeyCell);
                var off = d.DayOfWeek == DayOfWeek.Sunday || vm.Holidays.ContainsKey(d);
                var blocked = vm.BlockList.Any(b => d >= b.From && d <= b.To && VacationRules.BlockApplies(b, row.Employee, row.Employee.Department?.Name));
                if (off) cell.Background = Palette.Free;
                if (blocked) cell.Background = new SolidColorBrush(Color.FromArgb(0x55, 0xF9, 0x73, 0x16));
                if (row.Days.TryGetValue(d, out var kind))
                {
                    cell.Background = kind == AssignmentKind.Vacation ? Palette.Vacation : Palette.Sick;
                    Text(cell, kind == AssignmentKind.Vacation ? "U" : "K", bold: true);
                }
                cell.Cursor = Cursors.Hand;
                var emp = row.Employee;
                cell.MouseLeftButtonUp += async (_, _) => await vm.ToggleDayAsync(emp, d);
                Put(g, cell, 2 + r, 1 + i);
            }
            var a = Cell(bgKey: Palette.KeyCell); Text(a, row.Entitlement.ToString());
            var t = Cell(bgKey: Palette.KeyCell); Text(t, row.Taken.ToString());
            var rest = Cell(bgKey: Palette.KeyCell); Text(rest, row.Rest.ToString(), bold: true);
            if (row.Rest < 0) rest.Background = Palette.Error;
            Put(g, a, 2 + r, cStat); Put(g, t, 2 + r, cStat + 1); Put(g, rest, 2 + r, cStat + 2);
        }

        // Gleichzeitig im Urlaub
        var sum = Cell(bgKey: Palette.KeyHeader); Text(sum, "Gleichzeitig weg", bold: true, left: true);
        Put(g, sum, 2 + rows, 0);
        for (var i = 0; i < count; i++)
        {
            var d = days[i];
            var n = vm.PlanRows.Count(p => p.Days.TryGetValue(d, out var k) && k == AssignmentKind.Vacation);
            var c = Cell(bgKey: Palette.KeyHeader);
            Text(c, n == 0 ? "" : n.ToString(), bold: true);
            if (n > vm.MaxParallel) c.Background = Palette.Error;
            Put(g, c, 2 + rows, 1 + i);
        }
        Content = g;
    }
}
