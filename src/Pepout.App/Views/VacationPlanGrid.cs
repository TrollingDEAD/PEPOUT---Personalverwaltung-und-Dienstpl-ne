using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.App.Views;

/// <summary>
/// Monatsplanung: Personen × Tage. Klicken oder Ziehen über mehrere Tage setzt bzw. entfernt Urlaub.
/// Kopf (Tage) und Fuß (gleichzeitig weg) bleiben beim Scrollen stehen.
/// </summary>
public class VacationPlanGrid : UserControl
{
    private const double NameW = 250, StatW = 72, RestW = 140, RowH = 34, SectionH = 28, FooterH = 34;
    private static readonly CultureInfo De = new("de-DE");
    private static readonly Brush BlockTint = Frozen("#55F97316");

    private VacationViewModel? _vm;
    private readonly Dictionary<(int Employee, int Day), Border> _cells = [];
    private (int Employee, int Start, int End, bool Add, DateOnly Month)? _drag;
    private double _scroll;

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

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
        MouseLeftButtonUp += (_, _) => FinishDrag();
        MouseLeave += (_, _) => { if (Mouse.LeftButton != MouseButtonState.Pressed) FinishDrag(); };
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

    private static void Columns(Grid g, int days)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameW) });
        for (var i = 0; i < days; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 28 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(StatW) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(StatW) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RestW) });
    }

    private static bool IsOff(DateOnly d, VacationViewModel vm) =>
        d.DayOfWeek == DayOfWeek.Sunday || vm.Holidays.ContainsKey(d) || !vm.Config.SalesDays[VacationRules.DayIndex(d)];

    // ------------------------------------------------------------------ Aufbau

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;
        _cells.Clear();
        _drag = null;

        var first = vm.Month;
        var count = DateTime.DaysInMonth(first.Year, first.Month);
        var days = Enumerable.Range(0, count).Select(i => first.AddDays(i)).ToList();

        var root = new Grid { SnapsToDevicePixels = true };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = BuildHeader(vm, days);
        var body = new ScrollViewer { Content = BuildBody(vm, days), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var footer = BuildFooter(vm, days);

        void Align() { var m = new Thickness(0, 0, Math.Max(0, body.ActualWidth - body.ViewportWidth), 0); header.Margin = m; footer.Margin = m; }
        body.ScrollChanged += (_, _) => { _scroll = body.VerticalOffset; Align(); };
        body.SizeChanged += (_, _) => Align();

        Grid.SetRow(header, 0); Grid.SetRow(body, 1); Grid.SetRow(footer, 2);
        root.Children.Add(header); root.Children.Add(body); root.Children.Add(footer);
        Content = root;

        var keep = _scroll;
        Dispatcher.BeginInvoke(() => body.ScrollToVerticalOffset(keep), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private Grid BuildHeader(VacationViewModel vm, List<DateOnly> days)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, days.Count);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
        var today = DateOnly.FromDateTime(DateTime.Today);

        var name = Cell(Palette.KeyHeader);
        name.Child = new StackPanel
        {
            Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            Children = { Text(vm.MonthTitle, 14, bold: true, h: HorizontalAlignment.Left), Text("Klicken oder ziehen setzt Urlaub", 10.5, opacity: 0.6, h: HorizontalAlignment.Left) },
        };
        Put(g, name, 0, 0);

        for (var i = 0; i < days.Count; i++)
        {
            var d = days[i];
            var cell = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0.5));
            if (IsOff(d, vm)) cell.Background = Palette.WeekendTint;
            if (d == today) cell.Background = Palette.AccentTint(0.28);
            var holiday = vm.Holidays.TryGetValue(d, out var h) ? h : null;
            cell.ToolTip = holiday ?? d.ToString("dddd, dd. MMMM", De);
            cell.Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    Text(d.Day.ToString(), 13, bold: true),
                    Text(De.DateTimeFormat.GetShortestDayName(d.DayOfWeek), 10.5, opacity: 0.65),
                },
            };
            Put(g, cell, 0, 1 + i);
        }

        var s = 1 + days.Count;
        foreach (var (title, idx) in new[] { ("Anspruch", 0), ("Genommen", 1), ("Rest", 2) })
        {
            var c = Cell(Palette.KeyHeader);
            c.Child = Text(title, 12, bold: true);
            Put(g, c, 0, s + idx);
        }
        return g;
    }

    private Grid BuildBody(VacationViewModel vm, List<DateOnly> days)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, days.Count);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var s = 1 + days.Count;
        var r = 0;
        string? section = null;
        var zebra = false;

        foreach (var row in vm.PlanRows)
        {
            if (row.Section != section)
            {
                section = row.Section;
                zebra = false;
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SectionH) });
                var members = vm.PlanRows.Count(p => p.Section == section);
                var head = Cell(Palette.KeySection);
                var inner = new DockPanel();
                var stripe = new Border { Width = 5, Background = Palette.DeptBrush(row.SectionIndex) };
                DockPanel.SetDock(stripe, Dock.Left);
                inner.Children.Add(stripe);
                var label = Text(section, 12.5, bold: true, h: HorizontalAlignment.Left);
                label.Margin = new Thickness(12, 0, 0, 0);
                var cnt = Text($"{members} {(members == 1 ? "Person" : "Personen")}", 11, opacity: 0.65, h: HorizontalAlignment.Right);
                cnt.Margin = new Thickness(0, 0, 12, 0);
                DockPanel.SetDock(cnt, Dock.Right);
                inner.Children.Add(cnt);
                inner.Children.Add(label);
                head.Child = inner;
                Put(g, head, r, 0, 1, s + 3);
                r++;
            }

            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });
            var strip = Cell(Palette.KeyCell);
            if (zebra) strip.Background = Palette.Zebra;
            Put(g, strip, r, 0, 1, s + 3);
            Put(g, NameCell(row), r, 0);

            var emp = row.Employee;
            for (var i = 0; i < days.Count; i++)
            {
                var d = days[i];
                var cell = new Border { BorderThickness = new Thickness(0, 0, 0.5, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand };
                cell.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
                if (IsOff(d, vm)) cell.Background = Palette.WeekendTint;
                if (d == today) cell.Background = Palette.AccentTint(0.1);
                var blocked = vm.BlockList.Any(b => d >= b.From && d <= b.To && VacationRules.BlockApplies(b, emp, emp.Department?.Name));
                if (blocked) cell.Background = BlockTint;

                var hasVacation = false;
                if (row.Days.TryGetValue(d, out var kind))
                {
                    hasVacation = kind == AssignmentKind.Vacation;
                    cell.Child = new Border
                    {
                        Margin = new Thickness(2, 4, 2, 4), CornerRadius = new CornerRadius(5), Background = hasVacation ? Palette.Vacation : Palette.Sick,
                        Child = Text(hasVacation ? "U" : "K", 11.5, bold: true),
                        ToolTip = hasVacation ? "Urlaub" : "Krank",
                    };
                }
                else if (blocked) cell.ToolTip = "Urlaubssperre";

                var idx = i;
                var mode = !hasVacation;
                cell.MouseLeftButtonDown += (_, e) =>
                {
                    _drag = (emp.Id, idx, idx, mode, vm.Month);
                    Highlight(emp.Id);
                    e.Handled = true;
                };
                cell.MouseEnter += (_, _) =>
                {
                    if (_drag is { } dr && dr.Employee == emp.Id && Mouse.LeftButton == MouseButtonState.Pressed)
                    {
                        _drag = (dr.Employee, dr.Start, idx, dr.Add, dr.Month);
                        Highlight(emp.Id);
                    }
                    else if (_drag is not null && Mouse.LeftButton != MouseButtonState.Pressed) FinishDrag();
                };
                cell.MouseLeftButtonUp += (_, e) => { FinishDrag(); e.Handled = true; };

                _cells[(emp.Id, i)] = cell;
                Put(g, cell, r, 1 + i);
            }

            Put(g, StatCell(row.Entitlement.ToString()), r, s);
            Put(g, StatCell(row.Taken.ToString()), r, s + 1);
            Put(g, RestCell(row), r, s + 2);
            r++;
            zebra = !zebra;
        }

        if (r == 0)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(100) });
            Put(g, Text("Noch keine Mitarbeiter – unter „Mitarbeiter“ anlegen oder einen Plan importieren.", 13, opacity: 0.65), 0, 0, 1, s + 3);
        }
        return g;
    }

    private Grid BuildFooter(VacationViewModel vm, List<DateOnly> days)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, days.Count);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(FooterH) });
        var limit = vm.MaxParallel;

        var top = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top };
        top.SetResourceReference(Border.BackgroundProperty, Palette.KeyGrid);
        Put(g, top, 0, 0, 1, days.Count + 4);

        var label = Cell(Palette.KeyHeader);
        label.Child = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            Children = { Text("Gleichzeitig weg", 12.5, bold: true), Text($"  Limit {limit}", 11, opacity: 0.6) },
        };
        Put(g, label, 0, 0);

        for (var i = 0; i < days.Count; i++)
        {
            var d = days[i];
            var n = vm.PlanRows.Count(p => p.Days.TryGetValue(d, out var k) && k == AssignmentKind.Vacation);
            var cell = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0));
            if (n > 0)
            {
                cell.Child = new Border
                {
                    Margin = new Thickness(2, 5, 2, 5), CornerRadius = new CornerRadius(5), Background = n > limit ? Palette.Error : Palette.Vacation,
                    Child = Text(n.ToString(), 12, bold: true), ToolTip = n > limit ? $"{n} gleichzeitig im Urlaub – erlaubt sind {limit}" : $"{n} im Urlaub",
                };
            }
            Put(g, cell, 0, 1 + i);
        }
        return g;
    }

    private static UIElement NameCell(VacationPlanRow row)
    {
        var b = new Border { Background = Brushes.Transparent };
        var circle = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Palette.DeptBrush(row.SectionIndex), Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(row.Employee.LastName) ? "?" : row.Employee.LastName.Trim()[..1].ToUpperInvariant(),
                Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var dock = new DockPanel();
        DockPanel.SetDock(circle, Dock.Left);
        dock.Children.Add(circle);
        dock.Children.Add(Text(row.Employee.DisplayName, 13, h: HorizontalAlignment.Left));
        b.Child = dock;
        return b;
    }

    private static UIElement StatCell(string text)
    {
        var b = new Border { BorderThickness = new Thickness(0.5, 0, 0, 0) };
        b.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
        b.Child = Text(text, 12.5);
        return b;
    }

    private static UIElement RestCell(VacationPlanRow row)
    {
        var b = new Border { BorderThickness = new Thickness(0.5, 0, 0, 0) };
        b.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);

        var frac = row.Entitlement <= 0 ? 0 : Math.Clamp((double)row.Taken / row.Entitlement, 0, 1);
        var brush = row.Rest < 0 ? Palette.Error : row.Entitlement > 0 && frac >= 0.85 ? Palette.Warn : Palette.Ok;
        var bar = new Grid { Height = 5, Margin = new Thickness(14, 4, 14, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(frac, 0.0001), GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - frac, 0.0001), GridUnitType.Star) });
        var track = new Border { CornerRadius = new CornerRadius(2.5), Background = Brushes.Gray, Opacity = 0.25 };
        Grid.SetColumnSpan(track, 2);
        var fill = new Border { CornerRadius = new CornerRadius(2.5), Background = brush };
        bar.Children.Add(track); bar.Children.Add(fill);

        b.Child = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Text(row.Rest.ToString() + " Tage", 12.5, bold: true), bar },
        };
        return b;
    }

    // ------------------------------------------------------------------ Ziehen

    private void Highlight(int employeeId)
    {
        if (_drag is not { } d) return;
        var (lo, hi) = (Math.Min(d.Start, d.End), Math.Max(d.Start, d.End));
        foreach (var ((emp, idx), cell) in _cells.Where(kv => kv.Key.Employee == employeeId))
        {
            if (idx >= lo && idx <= hi) cell.Background = d.Add ? Palette.AccentTint(0.4) : Palette.Violation;
        }
    }

    private async void FinishDrag()
    {
        if (_drag is not { } d || _vm is null) return;
        _drag = null;
        var row = _vm.PlanRows.FirstOrDefault(r => r.Employee.Id == d.Employee);
        if (row is null) return;
        var lo = d.Month.AddDays(Math.Min(d.Start, d.End));
        var hi = d.Month.AddDays(Math.Max(d.Start, d.End));
        await _vm.SetRangeAsync(row.Employee, lo, hi, d.Add);
    }
}
