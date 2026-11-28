using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

/// <summary>Eine Person im Stundenkonto.</summary>
public class AccountVm
{
    public string Name { get; init; } = "";
    public string Initial { get; init; } = "";
    public int SectionIndex { get; init; }
    public Brush DeptBrush => Palette.DeptBrush(SectionIndex);
    public string Meta { get; init; } = "";
    public double Balance { get; init; }
    public string BalanceText { get; init; } = "";
    public double Scale { get; set; } = 1;
    public double WarnAt { get; init; }
    public double AlertAt { get; init; }
    public IReadOnlyList<double> Recent { get; init; } = [];
    public double RecentScale { get; set; } = 8;
    public Brush Level { get; init; } = Palette.Ok;
    public string LevelText { get; init; } = "";
    public string Advice { get; init; } = "";
    public bool HasAdvice => Advice.Length > 0;
}

/// <summary>Eine Person in der Fairness-Übersicht; die Maxima und Mittelwerte sind für alle Zeilen gleich.</summary>
public class FairVm
{
    public string Name { get; init; } = "";
    public string Initial { get; init; } = "";
    public int SectionIndex { get; init; }
    public Brush DeptBrush => Palette.DeptBrush(SectionIndex);
    public int Early { get; init; }
    public int Late { get; init; }
    public int Saturdays { get; init; }
    public int Sundays { get; init; }
    public double EarlyMax { get; set; } = 1; public double EarlyMean { get; set; }
    public double LateMax { get; set; } = 1; public double LateMean { get; set; }
    public double SatMax { get; set; } = 1; public double SatMean { get; set; }
    public double SunMax { get; set; } = 1; public double SunMean { get; set; }
    public Brush EarlyFill { get; init; } = ChartPalette.Neutral;
    public Brush LateFill { get; init; } = ChartPalette.Neutral;
    public Brush SatFill { get; init; } = ChartPalette.Neutral;
    public Brush SunFill { get; init; } = ChartPalette.Neutral;
    public int FreeSundays { get; init; }
    public int FreeTarget { get; init; }
    public string SundayText { get; init; } = "";
    public Brush SundayFill { get; init; } = Palette.Ok;
    public string Hint { get; init; } = "";
    public bool HasHint => Hint.Length > 0;
}

public static class ChartPalette
{
    public static readonly Brush Neutral = Freeze("#8890A4AE");
    public static readonly Brush Over = Freeze("#F2B134");

    private static Brush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

public record DemandWeekItem(string Label, DateOnly Monday, double Required, double Planned, double Capacity, string Tip);

public class DemandDayVm
{
    public string Day { get; init; } = "";
    public double Required { get; init; }
    public double Planned { get; init; }
    public double Max { get; init; } = 1;
    public string RequiredText { get; init; } = "";
    public string PlannedText { get; init; } = "";
    public string DiffText { get; init; } = "";
    public Brush DiffBrush { get; init; } = Palette.Ok;
    public Brush Fill { get; init; } = Palette.Ok;
}

/// <summary>Auswertung in drei Sichten: Stundenkonto (mit Abbau-Empfehlung), Fairness der Dienste, Personalbedarf.</summary>
public partial class EvaluationViewModel(WeekRepository weeks, BranchContext branch, PlanViewModel plan) : ObservableObject, IPage
{
    private static readonly CultureInfo De = new("de-DE");
    private static readonly string[] DayNames = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];

    [ObservableProperty] private int _tab;
    [ObservableProperty] private int _periodIndex = 1;
    [ObservableProperty] private DateOnly _demandMonday = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today));

    [ObservableProperty] private string _accountNote = "";
    [ObservableProperty] private string _fairNote = "";
    [ObservableProperty] private string _demandSummary = "";
    [ObservableProperty] private string _demandTitle = "";
    [ObservableProperty] private int _selectedWeek = -1;

    public ObservableCollection<StatChip> AccountKpis { get; } = [];
    public ObservableCollection<StatChip> FairKpis { get; } = [];
    public ObservableCollection<StatChip> DemandKpis { get; } = [];
    public ObservableCollection<AccountVm> Accounts { get; } = [];
    public ObservableCollection<FairVm> FairRows { get; } = [];
    public ObservableCollection<DemandDayVm> DemandDays { get; } = [];

    public IReadOnlyList<DemandWeekItem> DemandWeeks { get; private set; } = [];

    public BranchConfig Config => branch.Config;

    partial void OnPeriodIndexChanged(int value) => _ = LoadAsync();
    partial void OnDemandMondayChanged(DateOnly value) => _ = LoadAsync();

    public Task OnShownAsync()
    {
        // Der Bedarf folgt der Woche, die zuletzt im Wochenplan offen war.
        _suppressDemand = true;
        DemandMonday = plan.Monday;
        _suppressDemand = false;
        return LoadAsync();
    }

    private bool _suppressDemand;

    [RelayCommand] private void PrevWeek() => DemandMonday = DemandMonday.AddDays(-7);
    [RelayCommand] private void NextWeek() => DemandMonday = DemandMonday.AddDays(7);

    public void SelectWeek(int index)
    {
        if (index >= 0 && index < DemandWeeks.Count) DemandMonday = DemandWeeks[index].Monday;
    }

    private static string F(double v, bool sign = false) => (sign && v > 0 ? "+" : "") + v.ToString("0.0", De);

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (_suppressDemand) return;
        var cfg = branch.Config;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        var year = await weeks.LoadRangeActualAsync(branch.Id, new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31));

        // Farben je Abteilung wie im Wochenplan
        var sections = employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct().ToList();
        int Section(Employee e) => sections.IndexOf(e.Department?.Name ?? "Ohne Abteilung");
        static string Initial(Employee e) => string.IsNullOrWhiteSpace(e.LastName) ? "?" : e.LastName.Trim()[..1].ToUpperInvariant();

        BuildAccounts(employees, year, today, cfg, Section, Initial);
        BuildFairness(employees, year, today, cfg, Section, Initial);
        BuildHistory(employees, year, today, cfg, Section);
        await BuildCompareAsync(employees, today, cfg);
        await BuildDemandAsync(employees, cfg);
    }

    // ------------------------------------------------------------------ Stundenkonto

    private void BuildAccounts(IReadOnlyList<Employee> employees, IReadOnlyList<ShiftAssignment> year, DateOnly today, BranchConfig cfg,
        Func<Employee, int> section, Func<Employee, string> initial)
    {
        var rows = HourAccounts.Compute(employees, year, today, cfg);
        var advice = HourAccounts.Advice(rows, today, cfg).ToDictionary(a => a.Employee.Id, a => a.Text);

        var scale = Math.Max(cfg.AccountAlert * 1.4, rows.Count == 0 ? 1 : rows.Max(r => Math.Abs(r.Balance)) * 1.1);
        var recentScale = Math.Max(4, rows.Count == 0 ? 4 : rows.SelectMany(r => r.Recent).Select(Math.Abs).DefaultIfEmpty(4).Max());

        Accounts.Clear();
        foreach (var r in rows.OrderByDescending(r => Math.Abs(r.Balance)).ThenBy(r => r.Employee.LastName, StringComparer.CurrentCulture))
        {
            var sev = r.Level switch { AccountLevel.Alert => CheckSeverity.Error, AccountLevel.Warning => CheckSeverity.Warning, _ => CheckSeverity.Ok };
            Accounts.Add(new AccountVm
            {
                Name = r.Employee.DisplayName, Initial = initial(r.Employee), SectionIndex = section(r.Employee),
                Meta = $"Soll {r.Employee.WeeklyHours:0.#} Std · {r.WeeksPlanned} {(r.WeeksPlanned == 1 ? "Woche" : "Wochen")} geplant" +
                       (r.Carry != 0 ? $" · Übertrag {F(r.Carry, true)}" : ""),
                Balance = r.Balance, BalanceText = F(r.Balance, true), Scale = scale, WarnAt = cfg.AccountWarn, AlertAt = cfg.AccountAlert,
                Recent = r.Recent, RecentScale = recentScale, Level = Palette.For(sev),
                LevelText = r.Level switch { AccountLevel.Alert => "Alarm", AccountLevel.Warning => "Warnung", _ => "ok" },
                Advice = advice.GetValueOrDefault(r.Employee.Id, ""),
            });
        }

        var plus = rows.Where(r => r.Balance > 0).Sum(r => r.Balance);
        var minus = rows.Where(r => r.Balance < 0).Sum(r => r.Balance);
        var alarms = rows.Count(r => r.Level == AccountLevel.Alert);
        var warns = rows.Count(r => r.Level == AccountLevel.Warning);
        AccountKpis.Clear();
        AccountKpis.Add(new StatChip("Alarm", alarms.ToString(), alarms == 0 ? Palette.Ok : Palette.Error));
        AccountKpis.Add(new StatChip("Warnung", warns.ToString(), warns == 0 ? Palette.Ok : Palette.Warn));
        AccountKpis.Add(new StatChip("Plusstunden gesamt", F(plus, true) + " Std", Palette.Mid));
        AccountKpis.Add(new StatChip("Minusstunden gesamt", F(minus) + " Std", Palette.Mid));
        AccountNote = $"Konto = Übertrag + Summe (Ist − Soll) aller geplanten Wochen {today.Year}. Gestrichelte Marken: Warnung ±{cfg.AccountWarn:0.#} Std, Alarm ±{cfg.AccountAlert:0.#} Std. " +
                      "Abwesenheitstage zählen mit Soll ÷ 5, höchstens 5 pro Woche. Die kleinen Säulen zeigen die letzten vier Wochen.";
    }

    // ------------------------------------------------------------------ Fairness

    private void BuildFairness(IReadOnlyList<Employee> employees, IReadOnlyList<ShiftAssignment> year, DateOnly today, BranchConfig cfg,
        Func<Employee, int> section, Func<Employee, string> initial)
    {
        var from = PeriodIndex switch { 0 => today.AddDays(-28), 2 => new DateOnly(today.Year, 1, 1), _ => today.AddDays(-84) };
        var counted = employees.Where(e => e.Department is { CountsAsSales: true } && e.WeeklyHours > 0).ToList();
        var fair = Fairness.Compute(counted, year, cfg, from, today, today);

        double Mean(Func<FairnessRow, int> f) => fair.Count == 0 ? 0 : fair.Average(f);
        double Max(Func<FairnessRow, int> f) => fair.Count == 0 ? 1 : Math.Max(1, fair.Max(f));
        var (mE, mL, mS, mU) = (Mean(r => r.Early), Mean(r => r.Late), Mean(r => r.Saturdays), Mean(r => r.Sundays));
        var (xE, xL, xS, xU) = (Max(r => r.Early), Max(r => r.Late), Max(r => r.Saturdays), Max(r => r.Sundays));
        // Ein fairer Vergleich braucht Daten: erst ab drei geplanten Wochen im Zeitraum werden Auffälligkeiten markiert.
        var dataWeeks = year.Where(a => a.IsWork && a.Date >= from && a.Date <= today).Select(a => WeekMath.MondayOf(a.Date)).Distinct().Count();
        var enough = dataWeeks >= 3;
        bool High(double v, double mean) => enough && v >= 3 && v > mean * 1.3 + 1;
        Brush Fill(double v, double mean) => High(v, mean) ? ChartPalette.Over : ChartPalette.Neutral;

        FairRows.Clear();
        var risk = 0; var hints = 0;
        foreach (var r in fair.OrderBy(r => section(r.Employee)).ThenBy(r => r.Employee.LastName, StringComparer.CurrentCulture))
        {
            var h = new List<string>();
            if (High(r.Early, mE)) h.Add("viele Frühdienste");
            if (High(r.Late, mL)) h.Add("viele Spätdienste");
            if (High(r.Saturdays, mS)) h.Add("viele Samstage");
            if (High(r.Sundays, mU)) h.Add("viele Sonntage");
            if (r.SundaysAtRisk) { h.Add("Sonntagsruhe gefährdet"); risk++; }
            if (h.Count > 0) hints++;

            FairRows.Add(new FairVm
            {
                Name = r.Employee.DisplayName, Initial = initial(r.Employee), SectionIndex = section(r.Employee),
                Early = r.Early, Late = r.Late, Saturdays = r.Saturdays, Sundays = r.Sundays,
                EarlyMax = xE, EarlyMean = mE, LateMax = xL, LateMean = mL, SatMax = xS, SatMean = mS, SunMax = xU, SunMean = mU,
                EarlyFill = Fill(r.Early, mE), LateFill = Fill(r.Late, mL), SatFill = Fill(r.Saturdays, mS), SunFill = Fill(r.Sundays, mU),
                FreeSundays = r.FreeSundays, FreeTarget = cfg.MinFreeSundays,
                SundayText = $"{r.FreeSundays} frei · {r.RemainingSundays} offen",
                SundayFill = r.SundaysAtRisk ? Palette.Error : r.FreeSundays >= cfg.MinFreeSundays ? Palette.Ok : Palette.Warn,
                Hint = string.Join(" · ", h),
            });
        }

        FairNote = "Wie oft hatte jede Person Früh-, Spät-, Samstags- und Sonntagsdienste? Der senkrechte Strich ist der Durchschnitt, orange Balken liegen deutlich darüber. Die Sonntagsruhe zeigt die freien Sonntage des Jahres – der Strich ist die gesetzliche Mindestzahl." +
                   (enough ? "" : $"\nNoch zu wenig Daten für einen Vergleich: im gewählten Zeitraum sind nur {dataWeeks} {(dataWeeks == 1 ? "Woche" : "Wochen")} geplant. Auffälligkeiten werden ab drei Wochen markiert.");

        FairKpis.Clear();
        FairKpis.Add(new StatChip("Datenbasis", $"{dataWeeks} {(dataWeeks == 1 ? "Woche" : "Wochen")}", enough ? Palette.Ok : Palette.Warn));
        FairKpis.Add(new StatChip("Verglichene Personen", fair.Count.ToString(), Palette.Mid));
        FairKpis.Add(new StatChip("Mit Auffälligkeit", hints.ToString(), hints == 0 ? Palette.Ok : Palette.Warn));
        FairKpis.Add(new StatChip("Sonntagsruhe gefährdet", risk.ToString(), risk == 0 ? Palette.Ok : Palette.Error));
        FairKpis.Add(new StatChip("Ø Früh / Spät", $"{mE:0.#} / {mL:0.#}", Palette.Mid));
    }

    // ------------------------------------------------------------------ Personalbedarf

    private async Task BuildDemandAsync(IReadOnlyList<Employee> employees, BranchConfig cfg)
    {
        var from = DemandMonday.AddDays(-28);
        var to = DemandMonday.AddDays(7 * 5 - 1);
        var range = await weeks.LoadRangeAsync(branch.Id, from, to);
        var capacity = employees.Where(e => e.Department is { CountsAsSales: true }).Sum(e => e.WeeklyHours);

        var items = new List<DemandWeekItem>();
        for (var w = 0; w < 9; w++)
        {
            var m = from.AddDays(7 * w);
            var d = Demand.Compute(m, range.Where(a => a.Date >= m && a.Date < m.AddDays(7)), employees.ToList(), cfg);
            items.Add(new DemandWeekItem($"KW {WeekMath.IsoWeek(m)}", m, d.RequiredWeek, d.PlannedWeek, capacity,
                $"KW {WeekMath.IsoWeek(m)} ({m:dd.MM.})\nMindestbedarf {d.RequiredWeek:0} Std\nGeplant {d.PlannedWeek:0} Std\nVertrag {capacity:0} Std"));
        }
        DemandWeeks = items;
        SelectedWeek = 4;
        OnPropertyChanged(nameof(DemandWeeks));

        var sel = items[4];
        var summary = Demand.Compute(DemandMonday, range.Where(a => a.Date >= DemandMonday && a.Date < DemandMonday.AddDays(7)), employees.ToList(), cfg);
        DemandTitle = $"KW {WeekMath.IsoWeek(DemandMonday)}  ·  {DemandMonday:dd.MM.} – {DemandMonday.AddDays(6):dd.MM.yyyy}";

        var max = Math.Max(1, summary.Days.Select(d => Math.Max(d.Required, d.Planned)).DefaultIfEmpty(1).Max());
        DemandDays.Clear();
        foreach (var day in summary.Days.Where(x => x.Required > 0 || x.Planned > 0))
        {
            var diff = day.Planned - day.Required;
            DemandDays.Add(new DemandDayVm
            {
                Day = DayNames[day.Day], Required = day.Required, Planned = day.Planned, Max = max,
                RequiredText = F(day.Required) + " Std", PlannedText = F(day.Planned) + " Std",
                DiffText = (diff > 0 ? "+" : "") + F(diff) + " Std",
                DiffBrush = diff >= 0 ? Palette.Ok : Palette.Error, Fill = diff >= 0 ? Palette.Ok : Palette.Error,
            });
        }

        var reserve = summary.ContractHours - summary.RequiredWeek;
        DemandSummary = reserve >= 0
            ? $"Die Mindestbesetzung verlangt {F(summary.RequiredWeek)} Personenstunden pro Woche im Verkauf. Vertraglich stehen {F(summary.ContractHours)} Std zur Verfügung – rechnerisch {F(reserve)} Std Reserve, bevor Urlaub und Krankheit eingerechnet sind."
            : $"Die Mindestbesetzung verlangt {F(summary.RequiredWeek)} Personenstunden pro Woche im Verkauf, vertraglich stehen nur {F(summary.ContractHours)} Std zur Verfügung – es fehlen rechnerisch {F(-reserve)} Std (≈ {(-reserve / 40).ToString("0.0", De)} Vollzeitstellen).";

        DemandKpis.Clear();
        DemandKpis.Add(new StatChip("Bedarf", F(summary.RequiredWeek) + " Std", Palette.Mid));
        DemandKpis.Add(new StatChip("Geplant", F(summary.PlannedWeek) + " Std", summary.PlannedWeek >= summary.RequiredWeek ? Palette.Ok : Palette.Error));
        DemandKpis.Add(new StatChip("Vertrag", F(summary.ContractHours) + " Std", Palette.Mid));
        DemandKpis.Add(new StatChip(reserve >= 0 ? "Reserve" : "Lücke", F(Math.Abs(reserve)) + " Std", reserve >= 0 ? Palette.Ok : Palette.Error));
        _ = sel;
    }
}
