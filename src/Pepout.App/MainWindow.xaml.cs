using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pepout.Core.Import;
using Pepout.Core.Planning;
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
        // Raster füllt mindestens die sichtbare Breite (Sternspalten dehnen sich), sonst horizontal scrollen.
        PlanScroll.SizeChanged += (_, _) => PlanGrid.MinWidth = Math.Max(0, PlanScroll.ActualWidth - 20);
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

        var path = dlg.FileName;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            IReadOnlyList<string> sheets;
            try
            {
                sheets = await Task.Run(() => { using var f = File.OpenRead(path); return OdsPlanImporter.ListSheets(f); });
            }
            finally { Mouse.OverrideCursor = null; }

            var weekSheets = sheets.Where(s => s.StartsWith("KW", StringComparison.OrdinalIgnoreCase)).ToList();
            if (weekSheets.Count == 0) weekSheets = sheets.ToList();
            var current = $"KW {WeekMath.IsoWeek(DateOnly.FromDateTime(DateTime.Today)):00}";

            var picker = new SheetPickerWindow(weekSheets, current) { Owner = this };
            if (picker.ShowDialog() != true) return;

            var plans = new List<ImportedPlan>();
            var failed = new List<string>();
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                foreach (var sheet in picker.Selected)
                {
                    try
                    {
                        plans.Add(await Task.Run(() => { using var f = File.OpenRead(path); return OdsPlanImporter.Read(f, sheet); }));
                    }
                    catch (InvalidDataException ex) { failed.Add($"{sheet}: {ex.Message}"); }
                }
            }
            finally { Mouse.OverrideCursor = null; }

            if (plans.Count == 0)
            {
                MessageBox.Show(this, "Keine importierbaren Wochen gefunden.\n" + string.Join("\n", failed), "Import", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var first = plans[0];
            var ask = MessageBox.Show(this,
                $"{plans.Count} Woche(n): {string.Join(", ", plans.Select(p => $"{p.Sheet} ({p.Monday:dd.MM.yyyy})"))}\n" +
                $"{first.Employees.Count} Mitarbeiter in {first.Employees.Select(x => x.Department).Distinct().Count()} Abteilungen.\n\n" +
                "Vorhandene Mitarbeiter (gleicher Name) werden aktualisiert, die Einträge dieser Wochen überschrieben.\nImportieren?" +
                (plans.Sum(p => p.Warnings.Count) > 0 ? $"\n\nHinweise: {plans.Sum(p => p.Warnings.Count)} Felder nicht erkannt." : "") +
                (failed.Count > 0 ? $"\n\nÜbersprungen: {string.Join(", ", failed)}" : ""),
                "Import", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes) return;

            int newEmp = 0, updEmp = 0, entries = 0;
            foreach (var plan in plans)
            {
                var r = await _import.ImportAsync(plan);
                newEmp += r.NewEmployees; updEmp = Math.Max(updEmp, r.UpdatedEmployees); entries += r.Entries;
            }
            await _vm.Employees.LoadAsync();
            _vm.Plan.Monday = first.Monday;
            _vm.Plan.Message = $"Import: {plans.Count} Woche(n), {newEmp} neue Mitarbeiter, {entries} Einträge";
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
