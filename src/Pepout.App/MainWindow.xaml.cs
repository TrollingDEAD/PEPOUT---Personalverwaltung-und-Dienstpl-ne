using System.IO;
using System.Windows;
using System.Windows.Controls;
using Pepout.Core.Import;
using Pepout.Data;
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
    private readonly PlanImportService _import;

    public MainWindow(MainViewModel vm, PrintService print, UiSettings ui, PlanImportService import)
    {
        _import = import;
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

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "OpenDocument-Tabelle (*.ods)|*.ods", Title = "Dienstplan importieren" };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            ImportedPlan plan;
            await using (var f = File.OpenRead(dlg.FileName)) plan = OdsPlanImporter.Read(f);

            var ask = MessageBox.Show(this,
                $"Woche ab {plan.Monday:dd.MM.yyyy}: {plan.Employees.Count} Mitarbeiter in {plan.Employees.Select(x => x.Department).Distinct().Count()} Abteilungen.\n\n" +
                "Vorhandene Mitarbeiter (gleicher Name) werden aktualisiert, die Einträge dieser Woche überschrieben.\nImportieren?" +
                (plan.Warnings.Count > 0 ? $"\n\nHinweise: {plan.Warnings.Count} Felder nicht erkannt." : ""),
                "Import", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes) return;

            var r = await _import.ImportAsync(plan);
            await _vm.Employees.LoadAsync();
            _vm.Plan.Monday = plan.Monday;
            _vm.Plan.Message = $"Import: {r.NewEmployees} neu, {r.UpdatedEmployees} aktualisiert, {r.Entries} Einträge";
            Tabs.SelectedItem = PlanTab;
            await _vm.Plan.LoadAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Import fehlgeschlagen:\n" + ex.Message, "Import", MessageBoxButton.OK, MessageBoxImage.Error);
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
