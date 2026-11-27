using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Pepout.App.Services;
using Pepout.App.ViewModels;

namespace Pepout.App;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly UiSettings _ui;

    public MainWindow(ShellViewModel vm, UiSettings ui)
    {
        _ui = ui;
        InitializeComponent();
        DataContext = vm;
        Loaded += async (_, _) => await vm.StartCommand.ExecuteAsync(null);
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
