using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Personen × Fähigkeiten. Ein Klick auf eine Zelle schaltet die Fähigkeit um; die Fußzeile zählt, wer sie kann.</summary>
public class SkillMatrixGrid : UserControl
{
    private const double NameW = 250, RowH = 32, SectionH = 28, MinCol = 96;
    private SkillsViewModel? _vm;
    private double _scroll;

    public SkillMatrixGrid()
    {
        DataContextChanged += (_, e) => { Unhook(); _vm = e.NewValue as SkillsViewModel; Hook(); Rebuild(); };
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

    private static void Columns(Grid g, int skills)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameW) });
        for (var i = 0; i < skills; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = MinCol });
    }

    private void Rebuild()
    {
        if (_vm is null) return;
        var vm = _vm;
        var n = vm.Skills.Count;

        if (n == 0)
        {
            Content = new TextBlock
            {
                Text = "Noch keine Fähigkeiten – im Reiter „Verwalten“ anlegen oder einen Plan importieren.",
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.65, FontSize = 13,
            };
            return;
        }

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

    private static Grid BuildHeader(SkillsViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, vm.Skills.Count);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });

        var name = Cell(Palette.KeyHeader);
        var title = Text("Person", 13, bold: true, h: HorizontalAlignment.Left);
        title.Margin = new Thickness(14, 0, 0, 0);
        name.Child = title;
        Put(g, name, 0, 0);

        for (var i = 0; i < vm.Skills.Count; i++)
        {
            var s = vm.Skills[i];
            var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0.5));
            var sub = s.MinPresent > 0 ? $"mind. {s.MinPresent:0.#} anwesend" : "keine Mindestanzahl";
            c.Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0),
                Children = { Text(s.Name, 12.5, bold: true), Text(sub, 10, opacity: 0.6) },
            };
            c.ToolTip = $"{s.Name} · {s.HoldersText}";
            Put(g, c, 0, 1 + i);
        }
        return g;
    }

    private Grid BuildBody(SkillsViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, vm.Skills.Count);
        var r = 0;
        string? section = null;
        var zebra = false;

        foreach (var row in vm.Rows)
        {
            if (row.Department != section)
            {
                section = row.Department;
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
                Put(g, head, r, 0, 1, vm.Skills.Count + 1);
                r++;
            }

            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });
            var strip = Cell(Palette.KeyCell);
            if (zebra) strip.Background = Palette.Zebra;
            Put(g, strip, r, 0, 1, vm.Skills.Count + 1);

            var circle = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Palette.DeptBrush(row.SectionIndex), Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(row.Employee.LastName) ? "?" : row.Employee.LastName.Trim()[..1].ToUpperInvariant(),
                    Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var dock = new DockPanel();
            DockPanel.SetDock(circle, Dock.Left);
            dock.Children.Add(circle);
            dock.Children.Add(Text(row.Employee.DisplayName, 12.5, h: HorizontalAlignment.Left));
            Put(g, new Border { Child = dock, Background = Brushes.Transparent }, r, 0);

            for (var i = 0; i < vm.Skills.Count; i++)
            {
                var skill = vm.Skills[i];
                var has = row.Has.TryGetValue(skill.Id, out var h) && h;
                var cell = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, BorderThickness = new Thickness(0, 0, 0.5, 0) };
                cell.SetResourceReference(Border.BorderBrushProperty, Palette.KeyGrid);
                cell.ToolTip = $"{row.Employee.DisplayName} · {skill.Name}: {(has ? "kann" : "kann nicht")} – klicken zum Ändern";
                var today = DateOnly.FromDateTime(DateTime.Today);
                DateOnly? expires = row.Expiry.TryGetValue(skill.Id, out var ex) ? ex : null;
                var expired = has && expires is { } x1 && x1 < today;
                var soon = has && !expired && expires is { } x2 && x2 <= today.AddDays(60);
                cell.Child = Dot(has && !expired);
                if (has && expires is { } shown)
                {
                    var mark = new TextBlock
                    {
                        Text = expired ? "abgelaufen" : shown.ToString("dd.MM.yy"), FontSize = 8.5, Opacity = 0.85, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                        Foreground = expired ? Palette.Error : soon ? Palette.Warn : Brushes.Gray, IsHitTestVisible = false,
                    };
                    var stack = new Grid();
                    stack.Children.Add(cell.Child);
                    stack.Children.Add(mark);
                    cell.Child = stack;
                    cell.ToolTip = $"{row.Employee.DisplayName} · {skill.Name}: gilt bis {shown:dd.MM.yyyy}" + (expired ? " (abgelaufen)" : "");
                }
                var capturedRow = row;
                var capturedSkill = skill.Id;
                cell.ContextMenu = BuildMenu(vm, capturedRow, capturedSkill, has, expires);
                var id = skill.Id;
                cell.MouseLeftButtonUp += async (_, _) => await vm.ToggleAsync(row, id, !(row.Has.TryGetValue(id, out var cur) && cur));
                Put(g, cell, r, 1 + i);
            }

            r++;
            zebra = !zebra;
        }
        return g;
    }

    private static ContextMenu BuildMenu(SkillsViewModel vm, SkillRow row, int skillId, bool has, DateOnly? expires)
    {
        var menu = new ContextMenu();
        var set = new MenuItem { Header = expires is null ? "Ablaufdatum setzen …" : "Ablaufdatum ändern …", IsEnabled = has };
        set.Click += async (_, _) =>
        {
            var picked = PromptWindow.AskDate("Gilt bis", $"{row.Employee.DisplayName}: bis wann gilt die Qualifikation?", expires ?? DateOnly.FromDateTime(DateTime.Today.AddYears(1)));
            if (picked is { } date) await vm.SetExpiryAsync(row, skillId, date);
        };
        menu.Items.Add(set);
        var clear = new MenuItem { Header = "Ablaufdatum entfernen", IsEnabled = expires is not null };
        clear.Click += async (_, _) => await vm.SetExpiryAsync(row, skillId, null);
        menu.Items.Add(clear);
        return menu;
    }

    private static Border Dot(bool on)
    {
        var d = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1.5),
        };
        if (on)
        {
            d.Background = Palette.Ok;
            d.BorderBrush = Palette.Ok;
            d.Child = new TextBlock { Text = "✓", Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        else
        {
            d.Opacity = 0.35;
            d.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        }
        return d;
    }

    private static Grid BuildFooter(SkillsViewModel vm)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        Columns(g, vm.Skills.Count);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });

        var top = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top };
        top.SetResourceReference(Border.BackgroundProperty, Palette.KeyGrid);
        Put(g, top, 0, 0, 1, vm.Skills.Count + 1);

        var label = Cell(Palette.KeyHeader);
        var t = Text("Wer kann es", 12.5, bold: true, h: HorizontalAlignment.Left);
        t.Margin = new Thickness(14, 0, 0, 0);
        label.Child = t;
        Put(g, label, 0, 0);

        for (var i = 0; i < vm.Skills.Count; i++)
        {
            var s = vm.Skills[i];
            var c = Cell(Palette.KeyHeader, new Thickness(0, 0, 0.5, 0));
            var bad = s.Holders == 0 || s.Short;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Background = bad ? Palette.Error : Palette.Ok,
                Child = new TextBlock { Text = s.Holders.ToString(), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White },
                ToolTip = s.Holders == 0 ? "Niemand kann das – der Wochen-Check schlägt hier an." : s.Short ? $"Weniger Personen als die Mindestanzahl {s.MinPresent:0.#}." : s.HoldersText,
            };
            c.Child = chip;
            Put(g, c, 0, 1 + i);
        }
        return g;
    }
}
