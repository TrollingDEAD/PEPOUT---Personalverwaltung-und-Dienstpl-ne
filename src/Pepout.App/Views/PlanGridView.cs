using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.App.Views;

/// <summary>
/// Wochenraster. Bearbeitungsansicht: feststehende Kopfzeile mit Besetzung je Tag, einklappbare Abteilungen, Stunden mit Fortschritt.
/// Druckansicht ("Aushang"): nur Name, Tage und Hinweise – ohne Rechenwerte und Warnungen, immer hell.
/// </summary>
public class PlanGridView : UserControl
{
    /// <summary>Unterhalb dieser Breite wird horizontal gescrollt; darüber dehnen sich die Spalten.</summary>
    public const double MinContentWidth = 190 + 7 * 136 + 118 + 62 + 120;

    private const double PrintRowH = 32;

    public bool IsPrint { get; set; }

    private PlanViewModel? _vm;
    private Border? _headerHost;
    private readonly Dictionary<(int Employee, int Day), TextBox> _boxes = [];
    private readonly Dictionary<(int Employee, int Day), Border> _marks = [];
    private (int Row, int Day)? _anchor, _head;   // Mehrfachauswahl: Zeilenindex (sichtbare Personen) und Wochentag
    private int _selCount;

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
        _vm.CoverageChanged -= RebuildHeader;
        _vm.CoverageChanged += RebuildHeader;
    }

    private void Unhook()
    {
        if (_vm is null) return;
        _vm.RowsRebuilt -= Rebuild;
        _vm.CoverageChanged -= RebuildHeader;
    }

    /// <summary>Springt zur Zelle (Person × Tag); fehlt eine Angabe, wird die erste passende Zelle genommen.</summary>
    public void FocusEmployeeDay(int? employeeId, DateOnly? date)
    {
        if (employeeId is { } id && _vm?.EnsureVisible(id) == true) UpdateLayout();
        var match = _boxes
            .Where(kv => (employeeId is null || kv.Key.Employee == employeeId) && (date is null || kv.Key.Day == date.Value.DayNumber))
            .OrderBy(kv => kv.Key.Day).Select(kv => kv.Value).FirstOrDefault();
        if (match is null) return;
        match.BringIntoView();
        match.Focus();
        match.SelectAll();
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

    private void RebuildHeader()
    {
        if (_vm is null || IsPrint || _headerHost is null) return;
        _headerHost.Child = BuildHeader(_vm);
    }

    // ------------------------------------------------------------------ Bearbeitung

    private const int CDay0 = 1, CSum = 8, CDelta = 9, CNote = 10, ColCount = 11;

    private static void AddColumns(Grid g)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star), MinWidth = 190 });
        for (var i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star), MinWidth = 136 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 120 });
    }

    private UIElement BuildEditor(PlanViewModel vm)
    {
        _boxes.Clear();
        _marks.Clear();
        _anchor = _head = null;
        _selCount = 0;
        var root = new Grid { SnapsToDevicePixels = true };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _headerHost = new Border { Child = BuildHeader(vm) };
        Grid.SetRow(_headerHost, 0);
        root.Children.Add(_headerHost);

        var scroll = new ScrollViewer
        {
            Content = BuildBody(vm), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        // Kopfzeile genau so breit wie der Inhalt neben der Bildlaufleiste.
        scroll.ScrollChanged += (_, _) => _headerHost.Margin = new Thickness(0, 0, Math.Max(0, scroll.ActualWidth - scroll.ViewportWidth), 0);
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        return root;
    }

    private Grid BuildHeader(PlanViewModel vm)
    {
        var cfg = vm.Config;
        var g = new Grid { SnapsToDevicePixels = true };
        AddColumns(g);

        var nameHead = Cell(Palette.KeyHeader);
        nameHead.Child = new StackPanel
        {
            Margin = new Thickness(12, 8, 8, 8), VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Mitarbeiter", FontWeight = FontWeights.SemiBold, FontSize = 13 },
                Muted("Besetzung und Zeiten je Tag →"),
            },
        };
        Put(g, nameHead, 0, 0);

        for (var d = 0; d < 7; d++)
        {
            var date = vm.Monday.AddDays(d);
            var isToday = d == vm.TodayIndex;
            var profile = cfg.ProfileFor(date);
            var closed = profile.Closed || !cfg.SalesDays[d];
            var cell = Cell(Palette.KeyHeader);
            if (isToday) cell.Background = Palette.AccentTint(0.22);

            string? badge = profile.Label ?? (vm.Holidays.TryGetValue(date, out var holiday) ? holiday : closed ? "Ruhetag" : null);
            var top = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = vm.DayName(d), FontWeight = FontWeights.SemiBold, FontSize = 13 },
                    new TextBlock { Text = "  " + vm.DayDate(d), FontSize = 12, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Bottom },
                },
            };
            if (badge is not null)
            {
                cell.Background = Palette.WeekendTint;   // geschlossene Tage und Feiertage leicht abgesetzt
                if (isToday) cell.Background = Palette.AccentTint(0.22);
            }

            var bars = new UniformGrid { Rows = 1, Height = 28, Margin = new Thickness(0, 6, 0, 3) };
            foreach (var b in vm.DayBars.ElementAtOrDefault(d) ?? [])
            {
                bars.Children.Add(new Border
                {
                    Height = b.Height, Background = b.Fill, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0.6, 0, 0.6, 0),
                    CornerRadius = new CornerRadius(1.5, 1.5, 0, 0), ToolTip = b.Tip, Opacity = 0.9,
                });
            }

            var c = vm.Coverage[d];
            var nobodyWorks = c.Early + c.Mid + c.Late == 0;
            // Auf geschlossenen Tagen und Feiertagen ohne Dienst zeigt die Zeile den Grund statt lauter Nullen.
            var counts = new TextBlock
            {
                Text = badge is not null && nobodyWorks
                    ? badge + (c.Vacation > 0 ? $" · U {c.Vacation}" : "")
                    : $"F {c.Early} · M {c.Mid} · S {c.Late} · U {c.Vacation}" + (badge is not null ? " ★" : ""),
                FontSize = 11, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = badge ?? "Anwesend: Früh · Mittel · Spät · Urlaub",
            };

            cell.Child = new StackPanel { Margin = new Thickness(10, 6, 10, 6), Children = { top, bars, counts } };
            Put(g, cell, 0, CDay0 + d);
        }

        Put(g, Label("Σ / Soll", Palette.KeyHeader, bold: true), 0, CSum);
        Put(g, Label("±", Palette.KeyHeader, bold: true), 0, CDelta);
        Put(g, Label("Hinweise", Palette.KeyHeader, bold: true, left: true), 0, CNote);
        return g;
    }

    private Grid BuildBody(PlanViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        AddColumns(g);

        var filter = vm.Filter?.Trim() ?? "";
        bool Matches(PlanRow r) => filter.Length == 0 || r.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
        var visibleSections = vm.Rows.Where(r => !r.IsHeader && Matches(r)).Select(r => r.Section).ToHashSet();
        var rowH = vm.Compact ? 27.0 : 38.0;
        var today = vm.TodayIndex;
        var r = 0;
        var zebra = false;

        foreach (var row in vm.Rows)
        {
            if (row.IsHeader)
            {
                if (!visibleSections.Contains(row.Title)) continue;
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
                Put(g, SectionRow(vm, row), r, 0, 1, ColCount);
                r++;
                zebra = false;
                continue;
            }
            if (vm.IsCollapsed(row.Section) || !Matches(row)) continue;

            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowH) });
            var tint = zebra ? Palette.Zebra : null;

            Put(g, NameCell(row, vm.Compact, tint), r, 0);
            for (var d = 0; d < 7; d++) Put(g, DayElement(row.Cells[d], d, today), r, CDay0 + d);
            Put(g, SumCell(row, vm.Compact, tint), r, CSum);
            Put(g, DeltaCell(row, tint), r, CDelta);
            Put(g, NoteCell(row, tint), r, CNote);
            r++;
            zebra = !zebra;
        }

        if (r == 0)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(60) });
            var empty = new TextBlock
            {
                Text = vm.Rows.Count == 0 ? "Noch keine Mitarbeiter – unter „Mitarbeiter“ anlegen oder einen Plan importieren." : "Keine Person passt zur Suche.",
                Opacity = 0.65, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            Put(g, empty, 0, 0, 1, ColCount);
        }
        return g;
    }

    private static UIElement SectionRow(PlanViewModel vm, PlanRow row)
    {
        var collapsed = vm.IsCollapsed(row.Title);
        var grid = new Grid { Cursor = Cursors.Hand, Background = Brushes.Transparent };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var bar = new Border { Background = Palette.DeptBrush(row.SectionIndex) };
        var chevron = new Wpf.Ui.Controls.SymbolIcon
        {
            Symbol = collapsed ? Wpf.Ui.Controls.SymbolRegular.ChevronRight24 : Wpf.Ui.Controls.SymbolRegular.ChevronDown24,
            FontSize = 14, Margin = new Thickness(10, 0, 8, 0), Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center,
        };
        var name = new TextBlock { Text = row.Title, FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        var summary = new TextBlock { FontSize = 12, Opacity = 0.7, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        summary.SetBinding(TextBlock.TextProperty, new Binding(nameof(PlanRow.Summary)) { Source = row });

        Grid.SetColumn(bar, 0); Grid.SetColumn(chevron, 1); Grid.SetColumn(name, 2); Grid.SetColumn(summary, 3);
        grid.Children.Add(bar); grid.Children.Add(chevron); grid.Children.Add(name); grid.Children.Add(summary);
        grid.MouseLeftButtonUp += (_, _) => vm.ToggleSection(row.Title);
        grid.ToolTip = collapsed ? "Abteilung aufklappen" : "Abteilung einklappen";

        var border = Cell(Palette.KeySection);
        border.Child = grid;
        return border;
    }

    private static UIElement NameCell(PlanRow row, bool compact, Brush? tint)
    {
        var b = Cell(Palette.KeyCell);
        if (tint is not null) b.Background = tint;

        var size = compact ? 20.0 : 26.0;
        var circle = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Palette.DeptBrush(row.SectionIndex),
            Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = row.Initial, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = compact ? 10 : 12,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = row.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!compact) texts.Children.Add(Muted(row.SubText));

        var dock = new DockPanel();
        DockPanel.SetDock(circle, Dock.Left);
        dock.Children.Add(circle);
        dock.Children.Add(texts);
        b.Child = dock;
        return b;
    }

    private UIElement DayElement(DayCell cell, int day, int today)
    {
        var outer = Cell(Palette.KeyCell);
        outer.ContextMenu = BuildCellMenu(cell, day);
        if (day == today) outer.Background = Palette.AccentTint(0.09);
        else if (day >= 5) outer.Background = Palette.WeekendTint;

        var inner = new Border { Margin = new Thickness(3), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6) };
        inner.SetBinding(Border.BackgroundProperty, new Binding(nameof(DayCell.Background)) { Source = cell });
        inner.SetBinding(Border.BorderBrushProperty, new Binding(nameof(DayCell.Border)) { Source = cell });
        inner.SetBinding(ToolTipProperty, new Binding(nameof(DayCell.Tip)) { Source = cell });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

        var box = Editor(new Binding(nameof(DayCell.Text)) { Source = cell, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, center: true);
        _boxes[(cell.Row.Employee!.Id, cell.Date.DayNumber)] = box;
        Grid.SetColumn(box, 0);

        var hours = new TextBlock { FontSize = 11, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        hours.SetBinding(TextBlock.TextProperty, new Binding(nameof(DayCell.HoursText)) { Source = cell });
        Grid.SetColumn(hours, 1);

        grid.Children.Add(box);
        grid.Children.Add(hours);
        var sel = new Border
        {
            Background = Palette.AccentTint(0.30), BorderBrush = Palette.AccentTint(0.9), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6),
            IsHitTestVisible = false, Visibility = Visibility.Collapsed,
        };
        Grid.SetColumnSpan(sel, 2);
        grid.Children.Add(sel);
        _marks[(cell.Row.Employee!.Id, cell.Date.DayNumber)] = sel;
        box.GotKeyboardFocus += (_, _) => { if (_selCount <= 1) SetSelection(RowOf(cell), day, RowOf(cell), day); };
        box.PreviewKeyDown += (_, e) => OnCellKey(cell, day, box, e);
        box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0 || _anchor is not { } a) return;
            SetSelection(a.Row, a.Day, RowOf(cell), day);
            e.Handled = true;
        };
        var changedMark = new System.Windows.Shapes.Ellipse
        {
            Width = 7, Height = 7, Fill = Palette.Warn, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 3, 3, 0), IsHitTestVisible = false, ToolTip = "Seit dem Aushang (Veröffentlichung) geändert",
        };
        changedMark.SetBinding(VisibilityProperty, new Binding(nameof(DayCell.ChangedSincePublish)) { Source = cell, Converter = new BooleanToVisibilityConverter() });
        Grid.SetColumnSpan(changedMark, 2);
        grid.Children.Add(changedMark);
        inner.Child = grid;
        outer.Child = inner;
        return outer;
    }

    // ------------------------------------------------------------------ Mehrfachauswahl (Umschalt+Pfeil / Umschalt+Klick)

    private List<DayCell?[]> SelRows() => [.. _vm!.Rows.Where(r => !r.IsHeader && r.Employee is not null && _boxes.ContainsKey((r.Employee.Id, _vm.Monday.DayNumber))).Select(r => r.Cells)];

    private int RowOf(DayCell cell) => Math.Max(0, SelRows().FindIndex(c => c[0]?.Row == cell.Row));

    private void SetSelection(int r1, int d1, int r2, int d2)
    {
        if (_vm is null) return;
        _anchor = (r1, d1);
        _head = (r2, d2);
        var rows = SelRows();
        var monday = _vm.Monday.DayNumber;
        _selCount = 0;
        foreach (var (key, mark) in _marks) mark.Visibility = Visibility.Collapsed;
        for (var r = Math.Min(r1, r2); r <= Math.Max(r1, r2) && r < rows.Count; r++)
            for (var d = Math.Min(d1, d2); d <= Math.Max(d1, d2) && d < 7; d++)
                if (rows[r][d] is { } cell && _marks.TryGetValue((cell.Row.Employee!.Id, monday + d), out var mark))
                {
                    _selCount++;
                    mark.Visibility = _selCount > 1 || r1 != r2 || d1 != d2 ? Visibility.Visible : Visibility.Collapsed;
                }
        if (_selCount == 1) foreach (var (_, mark) in _marks) mark.Visibility = Visibility.Collapsed;
    }

    private IEnumerable<DayCell> Selected()
    {
        if (_anchor is not { } a || _head is not { } h || _vm is null) yield break;
        var rows = SelRows();
        for (var r = Math.Min(a.Row, h.Row); r <= Math.Max(a.Row, h.Row) && r < rows.Count; r++)
            for (var d = Math.Min(a.Day, h.Day); d <= Math.Max(a.Day, h.Day) && d < 7; d++)
                if (rows[r][d] is { } cell) yield return cell;
    }

    private void OnCellKey(DayCell cell, int day, TextBox box, KeyEventArgs e)
    {
        if (_vm is null) return;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var multi = _selCount > 1;

        if (shift && e.Key is Key.Left or Key.Right or Key.Up or Key.Down && shift)
        {
            var rows = SelRows();
            var a = _anchor ?? (RowOf(cell), day);
            var h = _head ?? a;
            h = e.Key switch
            {
                Key.Left => (h.Row, Math.Max(0, h.Day - 1)),
                Key.Right => (h.Row, Math.Min(6, h.Day + 1)),
                Key.Up => (Math.Max(0, h.Row - 1), h.Day),
                _ => (Math.Min(rows.Count - 1, h.Row + 1), h.Day),
            };
            SetSelection(a.Row, a.Day, h.Row, h.Day);
            e.Handled = true;
        }
        else if (multi && e.Key is Key.Delete or Key.Back)
        {
            foreach (var c in Selected().ToList()) c.Text = "";
            e.Handled = true;
        }
        else if (multi && ctrl && e.Key == Key.C)
        {
            Clipboard.SetText(cell.Text);
            e.Handled = true;
        }
        else if (multi && ctrl && e.Key == Key.V && Clipboard.ContainsText())
        {
            var text = Clipboard.GetText().Trim();
            foreach (var c in Selected().ToList()) c.Text = text;
            e.Handled = true;
        }
        else if (multi && e.Key == Key.Escape)
        {
            SetSelection(RowOf(cell), day, RowOf(cell), day);
            e.Handled = true;
        }
        else if (multi && e.Key is not (Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.System))
            SetSelection(RowOf(cell), day, RowOf(cell), day);
    }

    /// <summary>Rechtsklick auf ein Feld: Eintrag in die Woche übertragen oder Bereiche leeren.</summary>
    private ContextMenu BuildCellMenu(DayCell cell, int day)
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Func<Task> action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += async (_, _) => { if (_vm is not null) await action(); };
            return item;
        }
        var filled = cell.Entry.Kind != Pepout.Core.Models.AssignmentKind.Unplanned;
        var working = cell.Entry.HasTimes;
        var swap = new MenuItem { Header = "Dienst tauschen …", IsEnabled = working };
        swap.Click += (_, _) =>
        {
            if (_vm is null) return;
            var options = _vm.SwapOptions(cell);
            new SwapWindow(cell.Row.Title, cell.Date, cell.Entry, options, o => _vm.SwapAsync(cell, o)) { Owner = Window.GetWindow(this) }.ShowDialog();
        };
        menu.Items.Add(swap);
        menu.Items.Add(new Separator());
        if (day < 4) menu.Items.Add(Item("Bis Freitag ausfüllen", () => _vm!.FillRightAsync(cell, 4), filled));
        if (day < 6) menu.Items.Add(Item("Bis Sonntag ausfüllen", () => _vm!.FillRightAsync(cell, 6), filled));
        menu.Items.Add(new Separator());
        if (day < 6) menu.Items.Add(Item("Rest der Woche leeren", () => _vm!.ClearRangeAsync(cell.Row, day + 1, 6)));
        menu.Items.Add(Item("Wochenende leeren", () => _vm!.ClearRangeAsync(cell.Row, 5, 6)));
        menu.Items.Add(Item("Ganze Woche leeren", () => _vm!.ClearRangeAsync(cell.Row, 0, 6)));
        return menu;
    }

    private static UIElement SumCell(PlanRow row, bool compact, Brush? tint)
    {
        var b = Cell(Palette.KeyCell);
        if (tint is not null) b.Background = tint;

        var text = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(PlanRow.SumText)) { Source = row });

        var panel = new Grid { VerticalAlignment = VerticalAlignment.Center };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(text, 0);
        panel.Children.Add(text);

        if (!compact && row.Employee!.WeeklyHours > 0)
        {
            var bar = new ProgressBar { Height = 4, Margin = new Thickness(14, 4, 14, 0), Minimum = 0, IsHitTestVisible = false };
            bar.SetBinding(RangeBase.ValueProperty, new Binding(nameof(PlanRow.HoursValue)) { Source = row });
            bar.SetBinding(RangeBase.MaximumProperty, new Binding(nameof(PlanRow.SollValue)) { Source = row });
            bar.SetBinding(Control.ForegroundProperty, new Binding(nameof(PlanRow.HoursBrush)) { Source = row });
            Grid.SetRow(bar, 1);
            panel.Children.Add(bar);
        }
        b.Child = panel;
        return b;
    }

    private static UIElement DeltaCell(PlanRow row, Brush? tint)
    {
        var b = Cell(Palette.KeyCell);
        if (tint is not null) b.Background = tint;

        var chip = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var back = new Border { CornerRadius = new CornerRadius(10), Opacity = 0.25 };
        back.SetBinding(Border.BackgroundProperty, new Binding(nameof(PlanRow.HoursBrush)) { Source = row });
        var text = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, 2, 9, 2) };
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(PlanRow.DeltaText)) { Source = row });
        chip.Children.Add(back);
        chip.Children.Add(text);
        b.Child = chip;
        return b;
    }

    private static UIElement NoteCell(PlanRow row, Brush? tint)
    {
        var b = Cell(Palette.KeyCell);
        if (tint is not null) b.Background = tint;
        var box = Editor(new Binding(nameof(PlanRow.Note)) { Source = row, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, center: false);
        box.Padding = new Thickness(10, 0, 6, 0);
        box.SetBinding(ToolTipProperty, new Binding(nameof(PlanRow.Note)) { Source = row });   // lange Hinweise im Tooltip lesbar
        b.Child = box;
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
                b.BorderThickness = new Thickness(0.5);   // Aushang: Zellen mit vollem Rahmen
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
        var b = new Border { BorderThickness = new Thickness(0, 0, 0, 0.5) };
        b.SetResourceReference(Border.BackgroundProperty, bgKey);
        b.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
        return b;
    }

    private static TextBlock Muted(string text) => new() { Text = text, FontSize = 10.5, Opacity = 0.6, TextTrimming = TextTrimming.CharacterEllipsis };

    private static UIElement Label(string text, string bgKey, bool bold = false, bool left = false, double size = 12.5)
    {
        var b = Cell(bgKey);
        b.BorderThickness = new Thickness(0.5);
        b.Child = new TextBlock
        {
            Text = text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, FontSize = size,
            Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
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
            // Pfeiltasten wie in einer Tabelle: hoch/runter immer, links/rechts am Rand des Textes
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && e.Key is Key.Left or Key.Right or Key.Up or Key.Down) return;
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
