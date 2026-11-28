using System.IO;
using System.Windows;
using System.Windows.Input;
using Pepout.Core.Import;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.Services;

/// <summary>Dialogfolge für den Import eines bisherigen Plans: Datei wählen, Wochen wählen, bestätigen, übernehmen.</summary>
public class ImportWorkflow(PlanImportService import)
{
    /// <summary>Nach erfolgreichem Import: die erste importierte Woche.</summary>
    public event Action<DateOnly>? Imported;

    public async Task RunAsync()
    {
        var owner = Application.Current.MainWindow;
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Tabellen (*.ods, *.xlsx)|*.ods;*.xlsx;*.xlsm|OpenDocument-Tabelle (*.ods)|*.ods|Excel-Arbeitsmappe (*.xlsx)|*.xlsx;*.xlsm", Title = "Dienstplan importieren" };
        if (dlg.ShowDialog(owner) != true) return;
        var path = dlg.FileName;
        var excel = OdsPlanImporter.IsExcel(path);

        try
        {
            IReadOnlyList<string> sheets;
            Mouse.OverrideCursor = Cursors.Wait;
            try { sheets = await Task.Run(() => { using var f = File.OpenRead(path); return excel ? OdsPlanImporter.ListSheetsXlsx(f) : OdsPlanImporter.ListSheets(f); }); }
            finally { Mouse.OverrideCursor = null; }

            var weekSheets = sheets.Where(s => s.StartsWith("KW", StringComparison.OrdinalIgnoreCase)).ToList();
            if (weekSheets.Count == 0) weekSheets = [.. sheets];
            var current = $"KW {WeekMath.IsoWeek(DateOnly.FromDateTime(DateTime.Today)):00}";

            var picker = new SheetPickerWindow(weekSheets, current) { Owner = owner };
            if (picker.ShowDialog() != true) return;

            // Stammdaten-Blätter der bisherigen Mappe, falls vorhanden
            var hasSkills = sheets.Contains("Fähigkeiten");
            var hasStaff = sheets.Contains("Mitarbeiter");

            var plans = new List<ImportedPlan>();
            var failed = new List<string>();
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                foreach (var sheet in picker.Selected)
                {
                    try { plans.Add(await Task.Run(() => { using var f = File.OpenRead(path); return excel ? OdsPlanImporter.ReadXlsx(f, sheet) : OdsPlanImporter.Read(f, sheet); })); }
                    catch (InvalidDataException ex) { failed.Add($"{sheet}: {ex.Message}"); }
                }
            }
            finally { Mouse.OverrideCursor = null; }

            if (plans.Count == 0)
            {
                MessageBox.Show(owner, "Keine importierbaren Wochen gefunden.\n" + string.Join("\n", failed), "Import", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var first = plans[0];
            var warnings = plans.Sum(p => p.Warnings.Count);
            var report = ImportCheck.Analyze(plans, await import.ExistingPeopleAsync());
            var ask = MessageBox.Show(owner,
                $"{plans.Count} Woche(n): {string.Join(", ", plans.Select(p => $"{p.Sheet} ({p.Monday:dd.MM.yyyy})"))}\n" +
                $"{first.Employees.Count} Mitarbeiter in {first.Employees.Select(x => x.Department).Distinct().Count()} Abteilungen.\n\n" +
                "Vorhandene Mitarbeiter (gleicher Name) werden aktualisiert, die Einträge dieser Wochen überschrieben.\nImportieren?" +
                (warnings > 0 ? $"\n\nHinweise: {warnings} Felder nicht erkannt:\n  " + string.Join("\n  ", plans.SelectMany(p => p.Warnings).Take(8)) + (warnings > 8 ? "\n  …" : "") : "") +
                (report.HasFindings ? "\n\nPrüfung:\n" + report.ToText() : "") +
                (hasSkills || hasStaff ? $"\n\nZusätzlich gefunden und übernommen: {string.Join(", ", new[] { hasSkills ? "Fähigkeiten" : null, hasStaff ? "Mitarbeiter-Stammdaten (Soll, Urlaubsanspruch, Übertrag)" : null }.Where(x => x is not null))}." : "") +
                (failed.Count > 0 ? $"\n\nÜbersprungen: {string.Join(", ", failed)}" : ""),
                "Import", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes) return;

            var safety = SafetyBackup.Create("import");   // falls etwas nicht stimmt: unter Einstellungen › Sicherungen zurückholen
            foreach (var plan in plans) await import.ImportAsync(plan);

            SkillImport? skills = null;
            StaffMasterImport? staff = null;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                if (hasSkills) skills = await Task.Run(() => { using var f = File.OpenRead(path); return MasterImport.ParseSkills(excel ? OdsPlanImporter.ReadTableXlsx(f, "Fähigkeiten") : OdsPlanImporter.ReadTable(f, "Fähigkeiten")); });
                if (hasStaff) staff = await Task.Run(() => { using var f = File.OpenRead(path); return MasterImport.ParseStaff(excel ? OdsPlanImporter.ReadTableXlsx(f, "Mitarbeiter") : OdsPlanImporter.ReadTable(f, "Mitarbeiter")); });
            }
            catch (InvalidDataException) { /* Stammdaten sind optional: Plan ist schon importiert */ }
            finally { Mouse.OverrideCursor = null; }
            if (skills is not null || staff is not null) await import.ImportMasterAsync(skills, staff);
            if (safety is not null) Serilog.Log.Information("Sicherung vor Import: {Path}", safety);
            Imported?.Invoke(first.Monday);
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, "Import fehlgeschlagen:\n" + ex.Message, "Import", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
