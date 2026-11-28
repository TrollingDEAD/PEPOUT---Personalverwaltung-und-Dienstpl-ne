using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Pepout.App.Services;
using Pepout.App.ViewModels;

namespace Pepout.App;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly UiSettings _ui;

    private readonly CommandPaletteService _palette;

    public MainWindow(ShellViewModel vm, UiSettings ui, CommandPaletteService palette, NotificationService notifications)
    {
        _ui = ui;
        _palette = palette;
        notifications.Attach(this);
        notifications.UserIsLooking = () => IsActive && WindowState != WindowState.Minimized && vm.Current is DashboardViewModel;
        notifications.OnClick = () =>
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            vm.Navigate("dashboard");
        };
        InitializeComponent();
        DataContext = vm;
        Loaded += async (_, _) => await vm.StartCommand.ExecuteAsync(null);
        PreviewKeyDown += OnShortcut;

        // Einklappbare Gruppen der Seitenleiste: Zustand merken und beim Aufbau wiederherstellen
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Expander), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is System.Windows.Controls.Expander { Tag: "NavGroup", DataContext: CollectionViewGroup g } ex && g.Name is string name)
                ex.IsExpanded = !_ui.CollapsedNav.Contains(name);
        }));
        AddHandler(System.Windows.Controls.Expander.CollapsedEvent, new RoutedEventHandler((s, e) => NavGroupChanged(e, collapsed: true)));
        AddHandler(System.Windows.Controls.Expander.ExpandedEvent, new RoutedEventHandler((s, e) => NavGroupChanged(e, collapsed: false)));
    }

    private void NavGroupChanged(RoutedEventArgs e, bool collapsed)
    {
        if (e.OriginalSource is not System.Windows.Controls.Expander { Tag: "NavGroup", DataContext: CollectionViewGroup g } || g.Name is not string name) return;
        if (collapsed) { if (!_ui.CollapsedNav.Contains(name)) _ui.CollapsedNav.Add(name); } else _ui.CollapsedNav.Remove(name);
        _ui.Save();
    }

    private static readonly string[] NavKeys = ["dashboard", "plan", "day", "person", "time", "vacation", "evaluation", "employees", "rules"];

    /// <summary>
    /// Strg+1…9 wechselt die Seite, Alt+Pfeil links/rechts blättert durch den Zeitraum, Strg+Pos1 springt auf heute,
    /// Strg+Z / Strg+Y machen Änderungen rückgängig (Textfelder behalten ihr eigenes Rückgängig).
    /// </summary>
    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (DataContext is not ShellViewModel shell) return;
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (mods == ModifierKeys.Control && key == Key.K)
        {
            new CommandPaletteWindow(_palette).Show();
            e.Handled = true;
            return;
        }

        if (mods == ModifierKeys.Control && key is >= Key.D1 and <= Key.D9)
        {
            shell.Navigate(NavKeys[key - Key.D1]);
            e.Handled = true;
            return;
        }

        if (shell.Current is IPeriodNavigation nav)
        {
            if (mods == ModifierKeys.Alt && key == Key.Left) { nav.Earlier(); e.Handled = true; return; }
            if (mods == ModifierKeys.Alt && key == Key.Right) { nav.Later(); e.Handled = true; return; }
            if (mods == ModifierKeys.Control && key == Key.Home) { nav.Today(); e.Handled = true; return; }
        }

        if (shell.Current is IUndoable undo && mods == ModifierKeys.Control && key is Key.Z or Key.Y)
        {
            var focused = Keyboard.FocusedElement as TextBox;
            if (focused is not null && (key == Key.Z ? focused.CanUndo : focused.CanRedo)) return;   // Text im Feld zuerst
            _ = key == Key.Z ? undo.UndoAsync() : undo.RedoAsync();
            e.Handled = true;
        }
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        _ui.IsDark = !_ui.IsDark;
        ThemeService.Apply(_ui);
        _ui.Save();
    }

    private void Accent_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = AccentButton };
        foreach (var hex in ThemeService.AccentPresets)
        {
            var item = new MenuItem
            {
                Header = hex,
                Icon = new Ellipse { Width = 14, Height = 14, Fill = (Brush)new BrushConverter().ConvertFromString(hex)! },
            };
            item.Click += (_, _) =>
            {
                _ui.Accent = hex;
                ThemeService.Apply(_ui);
                _ui.Save();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
