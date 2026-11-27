using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Pepout.App.Services;
using Pepout.App.ViewModels;
using Pepout.App.Views;

namespace Pepout.App;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly MainViewModel _vm;
    private readonly PrintService _print;
    private readonly UiSettings _ui;

    public MainWindow(MainViewModel vm, PrintService print, UiSettings ui)
    {
        _vm = vm;
        _print = print;
        _ui = ui;
        InitializeComponent();
        DataContext = vm;
        Loaded += async (_, _) =>
        {
            await vm.StartCommand.ExecuteAsync(null);
            await vm.Plan.LoadAsync();
        };
    }

    private async void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Tabs || !IsLoaded) return;
        if (Tabs.SelectedItem == PlanTab) await _vm.Plan.LoadAsync();
    }

    private void Print_Click(object sender, RoutedEventArgs e) =>
        _print.Print(() => new PlanGridView { IsPrint = true, DataContext = _vm.Plan }, $"Dienstplan {_vm.Plan.Title}");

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
