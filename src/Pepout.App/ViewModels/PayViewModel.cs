using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public class PayRow(Employee employee, string section, int sectionIndex, PayLine line, EarningsStatus? earnings, int vacationDays, int sickDays)
{
    public Employee Employee { get; } = employee;
    public string Name => Employee.DisplayName;
    public string Section { get; } = section;
    public int SectionIndex { get; } = sectionIndex;
    public PayLine Line { get; } = line;
    public EarningsStatus? Earnings { get; } = earnings;
    public int VacationDays { get; } = vacationDays;
    public int SickDays { get; } = sickDays;
    public string Initial => string.IsNullOrWhiteSpace(Employee.LastName) ? "?" : Employee.LastName.Trim()[..1].ToUpperInvariant();
}

public record WeekCostRow(string Label, string Range, double Cost, double Budget, double Hours)
{
    public bool HasBudget => Budget > 0;
    public double Ratio => Budget <= 0 ? 0 : Cost / Budget;
    public Brush Brush => !HasBudget ? Palette.Mid : Ratio > 1 ? Palette.Error : Ratio > 0.9 ? Palette.Warn : Palette.Ok;
}

/// <summary>Abrechnung: Stunden, Zuschläge, Kosten und Verdienstgrenzen je Person und Monat, dazu Kosten je Woche gegen das Budget. Export für die Lohnabrechnung.</summary>
public partial class PayViewModel(WeekRepository weeks, BranchContext branch) : ObservableObject, IPage, IPeriodNavigation
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    [ObservableProperty] private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private string _message = "";

    public ObservableCollection<PayRow> Rows { get; } = [];
    public ObservableCollection<WeekCostRow> WeekRows { get; } = [];
    public ObservableCollection<StatChip> Stats { get; } = [];
    public IReadOnlyList<SurchargeRule> Rules { get; private set; } = [];
    public string Title => Month.ToString("MMMM yyyy", De);
    public bool HasRates { get; private set; }
    public event Action? Rebuilt;

    partial void OnMonthChanged(DateOnly value) { OnPropertyChanged(nameof(Title)); _ = LoadAsync(); }

    [RelayCommand] private void PrevMonth() => Month = Month.AddMonths(-1);
    [RelayCommand] private void NextMonth() => Month = Month.AddMonths(1);
    [RelayCommand] private void ThisMonth() => Month = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
    void IPeriodNavigation.Earlier() => PrevMonth();
    void IPeriodNavigation.Later() => NextMonth();
    void IPeriodNavigation.Today() => ThisMonth();

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var cfg = branch.Config;
        var from = Month;
        var to = Month.AddMonths(1).AddDays(-1);
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        var contracts = await weeks.LoadContractsAsync(branch.Id);
        var assignments = await weeks.LoadRangeActualAsync(branch.Id, from, to);
        var plan = await weeks.LoadRangeAsync(branch.Id, from, to);   // Urlaub und Krank stehen im Plan
        double Rate(Employee e, DateOnly d) => ContractRules.At(e, contracts, d).HourlyRate;

        Rules = cfg.Surcharges;
        HasRates = employees.Any(e => e.HourlyRate > 0 || contracts.Any(c => c.EmployeeId == e.Id && c.HourlyRate > 0));
        var sections = employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct().ToList();
        var lines = Surcharges.Compute(employees, assignments, cfg, Rate);
        var earnings = Earnings.ForMonth(employees, assignments, cfg, DateOnly.FromDateTime(DateTime.Today), Rate).ToDictionary(x => x.Employee.Id);

        Rows.Clear();
        foreach (var l in lines)
        {
            var e = l.Employee;
            var mine = plan.Where(a => a.EmployeeId == e.Id).ToList();
            var name = e.Department?.Name ?? "Ohne Abteilung";
            if (l.Hours == 0 && !mine.Any(a => a.Kind is AssignmentKind.Vacation or AssignmentKind.Sick)) continue;
            Rows.Add(new PayRow(e, name, sections.IndexOf(name), l, earnings.GetValueOrDefault(e.Id),
                mine.Count(a => a.Kind == AssignmentKind.Vacation), mine.Count(a => a.Kind == AssignmentKind.Sick)));
        }

        // Kosten je Woche (volle Wochen, die den Monat berühren)
        WeekRows.Clear();
        var monday = WeekMath.MondayOf(from);
        var allEmployees = employees;
        for (var m = monday; m <= to; m = m.AddDays(7))
        {
            var wk = await weeks.LoadRangeActualAsync(branch.Id, m, m.AddDays(6));
            var wl = Surcharges.Compute(allEmployees, wk, cfg, Rate);
            WeekRows.Add(new WeekCostRow($"KW {WeekMath.IsoWeek(m)}", $"{m:dd.MM.} – {m.AddDays(6):dd.MM.}", wl.Sum(x => x.Cost), cfg.WeeklyBudget, wl.Sum(x => x.Hours)));
        }

        var hours = Rows.Sum(r => r.Line.Hours);
        var cost = Rows.Sum(r => r.Line.Cost);
        var surchargeCost = Rows.Sum(r => r.Line.SurchargeCost);
        var exceeded = Rows.Count(r => r.Earnings is { ProjectedExceeded: true });
        var overBudget = WeekRows.Count(w => w.HasBudget && w.Ratio > 1);
        Stats.Clear();
        Stats.Add(new StatChip("Stunden", $"{hours.ToString("0.0", De)} Std", Palette.Mid));
        if (HasRates)
        {
            Stats.Add(new StatChip("Personalkosten", $"{cost.ToString("N0", De)} €", Palette.Mid));
            Stats.Add(new StatChip("davon Zuschläge", $"{surchargeCost.ToString("N0", De)} €", Palette.Mid));
        }
        else Stats.Add(new StatChip("Stundenlöhne", "nicht hinterlegt", Palette.Warn));
        Stats.Add(new StatChip("Verdienstgrenzen", exceeded == 0 ? "eingehalten" : $"{exceeded} überschritten", exceeded == 0 ? Palette.Ok : Palette.Error));
        if (cfg.WeeklyBudget > 0) Stats.Add(new StatChip("Budget", overBudget == 0 ? "eingehalten" : $"{overBudget} Wochen darüber", overBudget == 0 ? Palette.Ok : Palette.Warn));
        Rebuilt?.Invoke();
    }

    /// <summary>CSV für Lohnbüro oder Firmensoftware: je Person Stunden, Zuschlagsstunden, Löhne, Urlaubs- und Krankheitstage.</summary>
    [RelayCommand]
    private void ExportCsv()
    {
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"Abrechnung_{Month:yyyy-MM}.csv" };
        if (dlg.ShowDialog() != true) return;
        var sb = new StringBuilder("Personalnummer;Name;Stunden");
        foreach (var r in Rules) sb.Append($";{r.Name} (Std);{r.Name} (%)");
        sb.Append(";Grundlohn (EUR);Zuschläge (EUR);Gesamt (EUR);Urlaubstage;Krankheitstage\r\n");
        foreach (var row in Rows)
        {
            var e = row.Employee;
            sb.Append($"{e.PersonnelNumber};{e.LastName}, {e.FirstName};{row.Line.Hours.ToString("0.00", De)}");
            foreach (var r in Rules) sb.Append($";{row.Line.SurchargeHours.GetValueOrDefault(r.Name).ToString("0.00", De)};{r.Percent.ToString("0.##", De)}");
            sb.Append($";{row.Line.BaseCost.ToString("0.00", De)};{row.Line.SurchargeCost.ToString("0.00", De)};{row.Line.Cost.ToString("0.00", De)};{row.VacationDays};{row.SickDays}\r\n");
        }
        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
        Message = $"Exportiert: {dlg.FileName}";
    }
}
