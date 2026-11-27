using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public record AccountItem(string Name, string Department, string Soll, string Carry, string Ist, string SollTotal,
    string Balance, int Weeks, string Recent, string Level, Brush Indicator);

public record AdviceItem(string Name, string Balance, string Text);

public record FairnessItem(string Name, int Early, int Late, int Saturdays, int Sundays, string FreeSundays, string Hint);

public record DemandItem(string Day, string Required, string Planned, string Difference);

/// <summary>Auswertung: Stundenkonto, Abbauplan, Fairness bei Diensten und Personalbedarf.</summary>
public partial class EvaluationViewModel(WeekRepository weeks, BranchContext branch, PlanViewModel plan) : ObservableObject, IPage
{
    private static readonly CultureInfo De = new("de-DE");
    private static readonly string[] DayNames = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];

    public static IReadOnlyList<string> Periods { get; } = ["Letzte 4 Wochen", "Letzte 12 Wochen", "Dieses Jahr"];

    public ObservableCollection<AccountItem> Accounts { get; } = [];
    public ObservableCollection<AdviceItem> Advice { get; } = [];
    public ObservableCollection<FairnessItem> FairnessRows { get; } = [];
    public ObservableCollection<DemandItem> DemandRows { get; } = [];

    [ObservableProperty] private string _period = Periods[1];
    [ObservableProperty] private string _accountNote = "";
    [ObservableProperty] private string _demandSummary = "";
    [ObservableProperty] private string _demandTitle = "";

    partial void OnPeriodChanged(string value) => _ = LoadAsync();

    public Task OnShownAsync() => LoadAsync();

    private static string F(double v, bool sign = false) => (sign && v > 0 ? "+" : "") + v.ToString("0.0", De);

    [RelayCommand]
    public async Task LoadAsync()
    {
        var cfg = branch.Config;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        var year = await weeks.LoadRangeAsync(branch.Id, new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31));

        // Stundenkonto und Abbauplan
        var rows = HourAccounts.Compute(employees, year, today, cfg);
        Accounts.Clear();
        foreach (var r in rows.OrderByDescending(r => Math.Abs(r.Balance)))
            Accounts.Add(new AccountItem(r.Employee.DisplayName, r.Employee.Department?.Name ?? "", F(r.Employee.WeeklyHours),
                F(r.Carry, true), F(r.Ist), F(r.Soll), F(r.Balance, true), r.WeeksPlanned,
                string.Join("  ", r.Recent.Select(d => F(d, true))),
                r.Level switch { AccountLevel.Alert => "Alarm", AccountLevel.Warning => "Warnung", _ => "ok" },
                Palette.For(r.Level switch { AccountLevel.Alert => CheckSeverity.Error, AccountLevel.Warning => CheckSeverity.Warning, _ => CheckSeverity.Ok })));
        AccountNote = $"Konto = Übertrag + Summe (Ist − Soll) aller geplanten Wochen {today.Year}. Warnung ab ±{cfg.AccountWarn:0.#} Std, Alarm ab ±{cfg.AccountAlert:0.#} Std (Einstellungen). " +
                      "Abwesenheitstage zählen mit Soll ÷ 5, höchstens 5 pro Woche.";

        Advice.Clear();
        foreach (var a in HourAccounts.Advice(rows, today, cfg))
            Advice.Add(new AdviceItem(a.Employee.DisplayName, F(a.Balance, true), a.Text));

        // Fairness
        var from = Period switch
        {
            "Letzte 4 Wochen" => today.AddDays(-28),
            "Dieses Jahr" => new DateOnly(today.Year, 1, 1),
            _ => today.AddDays(-84),
        };
        var counted = employees.Where(e => e.Department is { CountsAsSales: true } && e.WeeklyHours > 0).ToList();
        var fair = Fairness.Compute(counted, year, cfg, from, today, today);
        double Mean(Func<FairnessRow, int> f) => fair.Count == 0 ? 0 : fair.Average(f);
        var (mEarly, mLate, mSat, mSun) = (Mean(r => r.Early), Mean(r => r.Late), Mean(r => r.Saturdays), Mean(r => r.Sundays));
        bool High(double v, double mean) => v > mean * 1.3 + 1;

        FairnessRows.Clear();
        foreach (var r in fair.OrderBy(r => r.Employee.LastName, StringComparer.CurrentCulture))
        {
            var hints = new List<string>();
            if (High(r.Early, mEarly)) hints.Add("viele Frühdienste");
            if (High(r.Late, mLate)) hints.Add("viele Spätdienste");
            if (High(r.Saturdays, mSat)) hints.Add("viele Samstage");
            if (High(r.Sundays, mSun)) hints.Add("viele Sonntage");
            if (r.SundaysAtRisk) hints.Add($"Sonntagsruhe gefährdet (min. {cfg.MinFreeSundays} freie Sonntage)");
            FairnessRows.Add(new FairnessItem(r.Employee.DisplayName, r.Early, r.Late, r.Saturdays, r.Sundays,
                $"{r.FreeSundays} frei, {r.RemainingSundays} offen", string.Join(" · ", hints)));
        }

        // Personalbedarf für die im Wochenplan gewählte Woche
        var data = await weeks.LoadAsync(branch.Id, plan.Monday);
        var d = Demand.Compute(plan.Monday, data.Assignments, data.Employees, cfg);
        DemandTitle = plan.Title;
        DemandRows.Clear();
        foreach (var day in d.Days.Where(x => x.Required > 0 || x.Planned > 0))
            DemandRows.Add(new DemandItem(DayNames[day.Day], F(day.Required), F(day.Planned), F(day.Planned - day.Required, true)));
        DemandSummary = $"Mindestbesetzung verlangt {F(d.RequiredWeek)} Personenstunden pro Woche im Verkauf. " +
                        $"Vertraglich stehen {F(d.ContractHours)} Std zur Verfügung" +
                        (d.Gap > 0
                            ? $" – es fehlen rechnerisch {F(d.Gap)} Std (≈ {d.FullTimeEquivalents.ToString("0.0", De)} Vollzeitstellen), bevor Urlaub und Krankheit eingerechnet sind."
                            : $" – das reicht rechnerisch ({F(-d.Gap)} Std Reserve), bevor Urlaub und Krankheit eingerechnet sind.");
    }
}
