using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.App.Services;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;
using Wpf.Ui.Controls;

namespace Pepout.App.ViewModels;

public record KpiTile(string Title, string Value, string Sub, Brush Accent, SymbolRegular Icon, string Target);

/// <summary>Eine Aufgabe mit Dringlichkeit und einer Aktion, die sie löst oder an die richtige Stelle führt.</summary>
/// <summary>Ein einzelner Befund unter einer Aufgabe: Klick zeigt die Stelle im Plan, optional gleich mit Lösung.</summary>
public record ActionDetail(string Text, ICommand Show, string? FixText = null, ICommand? Fix = null)
{
    public bool HasFix => Fix is not null;
}

public record ActionItem(Brush Accent, SymbolRegular Icon, string Title, string Detail, string ButtonText, ICommand Command,
    IReadOnlyList<ActionDetail>? Details = null)
{
    public IReadOnlyList<ActionDetail> Items => Details ?? [];
    public bool HasItems => Items.Count > 0;
}

public record WeekTile(string Title, string Range, double PlanPercent, string PlanText, string Issues, string Gaps,
    string Vacation, Brush Status, ICommand Open);

public record DayTile(string Title, string Sub, string Absent, Brush Status, ICommand Open);

public record SlotBar(string Label, string Count, double Height, Brush Fill, bool IsNow, string Tip);

public record PersonLine(string Name, string Time, Brush Chip);

public record SimpleLine(string Text, string Sub);

/// <summary>
/// Cockpit: beantwortet morgens die Fragen "Wie sieht heute aus, was ist dringend, was kommt auf mich zu?"
/// und führt mit einem Klick an die Stelle, wo es gelöst wird.
/// </summary>
public partial class DashboardViewModel : ObservableObject, IPage
{
    private static readonly CultureInfo De = new("de-DE");

    private readonly WeekRepository _weeks;
    private readonly IDbContextFactory<PepoutDbContext> _dbFactory;
    private readonly BranchContext _branch;
    private readonly ImportWorkflow _import;
    private readonly PlanViewModel _plan;
    private readonly DayViewModel _day;
    private readonly UiSettings _ui;
    private readonly NotificationService _notifier;

    public DashboardViewModel(WeekRepository weeks, IDbContextFactory<PepoutDbContext> dbFactory, BranchContext branch,
        ImportWorkflow import, PlanViewModel plan, DayViewModel day, UiSettings ui, NotificationService notifier)
    {
        _notifier = notifier;
        _weeks = weeks; _dbFactory = dbFactory; _branch = branch; _import = import; _plan = plan; _day = day; _ui = ui;
    }

    // ---- Cockpit anpassen: Bereiche ein- und ausblenden (gilt pro Rechner)
    private bool Shown(string key) => !_ui.HiddenCockpit.Contains(key);
    private void SetShown(string key, bool value)
    {
        if (value) _ui.HiddenCockpit.Remove(key); else if (!_ui.HiddenCockpit.Contains(key)) _ui.HiddenCockpit.Add(key);
        _ui.Save();
    }

    public bool ShowKpis { get => Shown("kpis"); set { SetShown("kpis", value); OnPropertyChanged(); } }
    public bool ShowActions { get => Shown("actions"); set { SetShown("actions", value); OnPropertyChanged(); } }
    public bool ShowLists { get => Shown("lists"); set { SetShown("lists", value); OnPropertyChanged(); } }
    public bool ShowToday { get => Shown("today"); set { SetShown("today", value); OnPropertyChanged(); } }
    public bool ShowDays { get => Shown("days"); set { SetShown("days", value); OnPropertyChanged(); } }
    public bool ShowWeeks { get => Shown("weeks"); set { SetShown("weeks", value); OnPropertyChanged(); } }

    [ObservableProperty] private string _greeting = "";
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _todayLabel = "";
    [ObservableProperty] private bool _isClosedToday;
    [ObservableProperty] private bool _allGood;

    public ObservableCollection<KpiTile> Kpis { get; } = [];
    public ObservableCollection<ActionItem> Actions { get; } = [];
    public ObservableCollection<SlotBar> TodaySlots { get; } = [];
    public ObservableCollection<PersonLine> OnDuty { get; } = [];
    public ObservableCollection<SimpleLine> Absent { get; } = [];
    public ObservableCollection<WeekTile> Weeks { get; } = [];
    public ObservableCollection<DayTile> Days { get; } = [];
    public ObservableCollection<SimpleLine> Accounts { get; } = [];
    public ObservableCollection<SimpleLine> Vacations { get; } = [];

    /// <summary>Schlüssel der Zielseite (siehe Shell).</summary>
    public event Action<string>? NavigateRequested;

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand] private void Open(string? target) { if (target is not null) NavigateRequested?.Invoke(target); }
    [RelayCommand] private Task ImportAsync() => _import.RunAsync();

    private ICommand ToWeek(DateOnly monday) => new RelayCommand(() => { _plan.Monday = monday; NavigateRequested?.Invoke("plan"); });
    private ICommand ToDay(DateOnly date) => new RelayCommand(() => { _day.Day = date.ToDateTime(TimeOnly.MinValue); NavigateRequested?.Invoke("day"); });
    private ICommand ToItem(DateOnly monday, CheckItem item) =>
        new AsyncRelayCommand(async () => { await _plan.JumpToAsync(monday, item.EmployeeId, item.Date); NavigateRequested?.Invoke("plan"); });

    private ICommand ToFix(DateOnly monday, Gap gap) =>
        new AsyncRelayCommand(async () => { await _plan.JumpToAsync(monday, null, gap.Date, gap); NavigateRequested?.Invoke("plan"); });

    /// <summary>Die ersten Befunde einer Woche als anklickbare Zeilen; bei Lücken mit "Einspringer suchen".</summary>
    private IReadOnlyList<ActionDetail> DetailsFor(DateOnly monday, IEnumerable<CheckResult> results, int max = 5) =>
    [
        .. results.SelectMany(r => r.Items.Select(i => (r, i))).Take(max)
            .Select(x => new ActionDetail(x.i.Text, ToItem(monday, x.i), x.i.Gap is null ? null : "Einspringer suchen", x.i.Gap is null ? null : ToFix(monday, x.i.Gap)))
    ];

    private ICommand ToPage(string key) => new RelayCommand(() => NavigateRequested?.Invoke(key));

    private ICommand StandardWeek(DateOnly monday) => new AsyncRelayCommand(async () =>
    {
        _plan.Monday = monday;
        await _plan.ApplyStandardWeekAsync(null);
        NavigateRequested?.Invoke("plan");
    });

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        try { await BuildAsync(); }
        finally { IsLoading = false; }
    }

    private static Brush Sev(CheckSeverity s) => Palette.For(s);

    private async Task BuildAsync()
    {
        var cfg = _branch.Config;
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var monday = WeekMath.MondayOf(today);

        Greeting = now.Hour < 11 ? "Guten Morgen" : now.Hour < 17 ? "Guten Tag" : "Guten Abend";
        Subtitle = $"{today.ToString("dddd, dd. MMMM yyyy", De)}  ·  KW {WeekMath.IsoWeek(today)}  ·  {_branch.Current.Name}";
        TodayLabel = today.ToString("dddd, dd.MM.", De);

        // vier Wochen laden und prüfen
        var data = new List<WeekData>();
        var results = new List<IReadOnlyList<CheckResult>>();
        for (var w = 0; w < 4; w++)
        {
            var d = await _weeks.LoadAsync(_branch.Id, monday.AddDays(7 * w));
            data.Add(d);
            results.Add(WeekChecker.Run(new WeekContext(monday.AddDays(7 * w), cfg, d.Employees, d.Assignments, d.Extras, d.Before)));
        }
        var employees = data[0].Employees;
        var byId = employees.ToDictionary(e => e.Id);
        var todayIdx = VacationRules.DayIndex(today);

        // ---- heute
        var todays = data[0].Assignments.Where(a => a.Date == today).ToList();
        var working = todays.Where(a => a.IsWork).OrderBy(a => a.Start).ThenBy(a => byId[a.EmployeeId].LastName).ToList();
        var sick = todays.Count(a => a.Kind == AssignmentKind.Sick);
        var vacToday = todays.Count(a => a.Kind == AssignmentKind.Vacation);
        var todayProfile = cfg.ProfileFor(today);
        IsClosedToday = todayProfile.Closed;

        OnDuty.Clear();
        foreach (var a in working)
        {
            var e = byId[a.EmployeeId];
            OnDuty.Add(new PersonLine(e.DisplayName, ShiftParser.FormatPosting(a.ToEntry()), Palette.For(a.ToEntry(), cfg)));
        }

        Absent.Clear();
        foreach (var a in todays.Where(a => a.ToEntry().IsAbsence).OrderBy(a => a.Kind))
            Absent.Add(new SimpleLine(byId[a.EmployeeId].DisplayName, ShiftParser.FormatPosting(a.ToEntry())));

        // Zeitstrahl der Besetzung heute
        var slots = SlotCoverage.Slots(cfg);
        var counts = SlotCoverage.Count(monday, data[0].Assignments, byId, cfg)[todayIdx];
        var min = todayProfile.Closed ? 0 : todayProfile.MinStaff;
        var peak = Math.Max(1, Math.Max(counts.DefaultIfEmpty(0).Max(), min));
        TodaySlots.Clear();
        for (var i = 0; i < slots.Count; i++)
        {
            var isNow = now.TimeOfDay >= slots[i].ToTimeSpan() && now.TimeOfDay < slots[i].ToTimeSpan() + TimeSpan.FromMinutes(30);
            var lacking = min > 0 && counts[i] < min;
            TodaySlots.Add(new SlotBar(slots[i].Minute == 0 || i == 0 ? slots[i].ToString("HH\\:mm") : "", counts[i].ToString(),
                Math.Max(4, 96.0 * counts[i] / peak), lacking ? Palette.Error : min > 0 ? Palette.Ok : Palette.Mid, isNow,
                $"{slots[i]:HH\\:mm}: {counts[i]} anwesend" + (min > 0 ? $" (Minimum {min})" : "")));
        }

        var gapsToday = results[0].Where(r => r.Key is "staffing" or "cash" or "close" or "skills")
            .SelectMany(r => r.Items).Where(i => i.Date == today && i.Gap is not null).ToList();

        // ---- offene Anträge, Konten, Sonntage
        int openRequests;
        DateOnly? oldestOpen = null;
        await using (var db = await _dbFactory.CreateDbContextAsync())
        {
            var open = await db.VacationRequests.AsNoTracking()
                .Where(r => r.Status == VacationStatus.Open && r.Employee!.BranchId == _branch.Id).ToListAsync();
            openRequests = open.Count;
            if (open.Count > 0) oldestOpen = open.Min(r => r.From);
        }

        var yearEmployees = await _weeks.LoadEmployeesAsync(_branch.Id);
        var year = await _weeks.LoadRangeActualAsync(_branch.Id, new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31));
        var accounts = HourAccounts.Compute(yearEmployees, year, today, cfg);
        var alarms = accounts.Where(a => a.Level == AccountLevel.Alert).ToList();
        var warns = accounts.Where(a => a.Level == AccountLevel.Warning).ToList();
        var counted = yearEmployees.Where(e => e.Department is { CountsAsSales: true } && e.WeeklyHours > 0).ToList();
        var sundayRisk = Fairness.Compute(counted, year, cfg, today.AddDays(-28), today, today).Where(r => r.SundaysAtRisk).ToList();

        // ---- Kennzahlen
        var issuesThisWeek = results[0].Where(r => r.Severity != CheckSeverity.Ok).Sum(r => r.Count);
        var worstThisWeek = results[0].Select(r => r.Severity).DefaultIfEmpty().Max();
        Kpis.Clear();
        Kpis.Add(new KpiTile("Heute im Dienst", IsClosedToday ? "–" : working.Count.ToString(),
            IsClosedToday ? "Ruhetag" : $"von {employees.Count} aktiven Personen", Palette.Ok, SymbolRegular.People24, "day"));
        Kpis.Add(new KpiTile("Lücken heute", gapsToday.Count.ToString(),
            gapsToday.Count == 0 ? "Besetzung passt" : "Einspringer suchen", Sev(gapsToday.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Error),
            SymbolRegular.PersonSwap24, "day"));
        Kpis.Add(new KpiTile("Hinweise diese Woche", issuesThisWeek.ToString(),
            issuesThisWeek == 0 ? "alles in Ordnung" : "im Wochenplan prüfen", Sev(worstThisWeek), SymbolRegular.ShieldCheckmark24, "plan"));
        Kpis.Add(new KpiTile("Offene Urlaubsanträge", openRequests.ToString(),
            openRequests == 0 ? "keine offen" : $"ältester ab {oldestOpen:dd.MM.}", Sev(openRequests == 0 ? CheckSeverity.Ok : CheckSeverity.Warning),
            SymbolRegular.WeatherSunny24, "vacation"));
        Kpis.Add(new KpiTile("Abwesend heute", (sick + vacToday).ToString(),
            $"{vacToday} Urlaub · {sick} krank", Palette.Mid, SymbolRegular.Stethoscope24, "sick"));
        Kpis.Add(new KpiTile("Stundenkonten", (alarms.Count + warns.Count).ToString(),
            alarms.Count + warns.Count == 0 ? "alle im grünen Bereich" : $"{alarms.Count} Alarm · {warns.Count} Warnung",
            Sev(alarms.Count > 0 ? CheckSeverity.Error : warns.Count > 0 ? CheckSeverity.Warning : CheckSeverity.Ok),
            SymbolRegular.DataBarVertical24, "evaluation"));

        // ---- Wochen-Vorausschau
        Weeks.Clear();
        for (var w = 0; w < 4; w++)
        {
            var m = monday.AddDays(7 * w);
            var d = data[w];
            var planned = d.Employees.Where(e => e.WeeklyHours > 0).ToList();
            var salesDays = Enumerable.Range(0, 7).Where(i => cfg.SalesDays[i]).ToList();
            var total = planned.Count * salesDays.Count;
            var filled = planned.Sum(e => salesDays.Count(i => d.Assignments.Any(a => a.EmployeeId == e.Id && a.Date == m.AddDays(i))));
            var pct = total == 0 ? 0 : 100.0 * filled / total;
            var res = results[w];
            var issues = res.Where(r => r.Severity != CheckSeverity.Ok).Sum(r => r.Count);
            var gaps = res.FirstOrDefault(r => r.Key == "staffing")?.Count ?? 0;
            var worst = res.Select(r => r.Severity).DefaultIfEmpty().Max();
            // Eine noch kaum geplante Woche hat keine "Hinweise", sie ist einfach noch offen.
            var untouched = w > 0 && pct < 10;
            var status = untouched || pct < 50 && w > 0 ? Palette.Mid : Sev(worst);
            Weeks.Add(new WeekTile($"KW {WeekMath.IsoWeek(m)}" + (w == 0 ? " · diese Woche" : w == 1 ? " · nächste Woche" : ""),
                $"{m:dd.MM.} – {m.AddDays(6):dd.MM.}", pct, untouched ? "noch nicht geplant" : $"{pct:0} % geplant",
                untouched ? "Prüfung ab Planungsbeginn" : issues == 0 ? "keine Hinweise" : $"{issues} Hinweise",
                untouched ? "" : gaps == 0 ? "keine Lücken" : $"{gaps} Halbstd. unterbesetzt",
                $"{d.Assignments.Count(a => a.Kind == AssignmentKind.Vacation)} Urlaubstage", status, ToWeek(m)));
        }

        // ---- nächste sieben Tage
        Days.Clear();
        for (var i = 0; i < 7; i++)
        {
            var date = today.AddDays(i);
            var wk = (date.DayNumber - monday.DayNumber) / 7;
            if (wk >= data.Count) break;
            var wd = data[wk];
            var wm = monday.AddDays(7 * wk);
            var idx = VacationRules.DayIndex(date);
            var dayAssignments = wd.Assignments.Where(a => a.Date == date).ToList();
            var abs = dayAssignments.Count(a => a.ToEntry().IsAbsence);
            var dayGaps = results[wk].Where(r => r.Key is "staffing" or "cash" or "close" or "skills").SelectMany(r => r.Items).Count(it => it.Date == date);
            var dayProfile = cfg.ProfileFor(date);
            var dmin = dayProfile.Closed ? 0 : dayProfile.MinStaff;
            var anyWork = dayAssignments.Any(a => a.IsWork);
            Brush status = dmin <= 0 || !anyWork ? Palette.Mid : dayGaps > 0 ? Palette.Error : Palette.Ok;
            var title = i == 0 ? "Heute" : i == 1 ? "Morgen" : date.ToString("ddd dd.MM.", De);
            var sub = dmin <= 0 ? "geschlossen" : !anyWork ? "noch nicht geplant" : dayGaps > 0 ? $"{dayGaps} Lücke(n)" : "Besetzung ok";
            Days.Add(new DayTile(title, sub, abs == 0 ? "" : $"{abs} abwesend", status, ToDay(date)));
            _ = wm;
        }

        // ---- Handlungsbedarf, nach Dringlichkeit
        Actions.Clear();
        if (gapsToday.Count > 0)
            Actions.Add(new ActionItem(Palette.Error, SymbolRegular.ErrorCircle24, $"Heute {gapsToday.Count} Lücke(n) in der Besetzung",
                string.Join(" · ", gapsToday.Take(3).Select(g => g.Text)), "Tagesansicht", ToDay(today),
                [.. gapsToday.Take(5).Select(g => new ActionDetail(g.Text, ToItem(monday, g), "Einspringer suchen", ToFix(monday, g.Gap!)))]));

        // Wochen, die noch gar nicht geplant sind, erzeugen keine Prüfmeldungen – dafür gibt es den Planungsvorschlag.
        bool Meaningful(int w) => w == 0 || Weeks[w].PlanPercent >= 10;

        for (var w = 0; w < 4; w++)
        {
            if (!Meaningful(w)) continue;
            var errors = results[w].Where(r => r.Severity == CheckSeverity.Error && !(w == 0 && r.Key == "staffing" && gapsToday.Count > 0 && r.Items.All(i => i.Date == today))).ToList();
            if (errors.Count == 0) continue;
            var m = monday.AddDays(7 * w);
            Actions.Add(new ActionItem(Palette.Error, SymbolRegular.ShieldError24, $"KW {WeekMath.IsoWeek(m)}: {errors.Sum(r => r.Count)} schwere Hinweise",
                string.Join(" · ", errors.Select(r => $"{r.Title} {r.Count}")), "Im Plan öffnen", ToWeek(m), DetailsFor(m, errors)));
        }

        if (openRequests > 0)
            Actions.Add(new ActionItem(Palette.Warn, SymbolRegular.WeatherSunny24, $"{openRequests} Urlaubsantrag/-anträge warten auf Entscheidung",
                $"Ältester Antrag beginnt am {oldestOpen:dd.MM.yyyy}. Die Prüfung zeigt Sperren, Limit und Resturlaub.", "Anträge prüfen", ToPage("vacation")));

        for (var w = 1; w < 4; w++)
        {
            var wk = Weeks[w];
            if (wk.PlanPercent >= 60) continue;
            if (w > 1 && Weeks[w - 1].PlanPercent < 60) continue;   // erst die davorliegende Woche planen
            var m = monday.AddDays(7 * w);
            Actions.Add(new ActionItem(Palette.Warn, SymbolRegular.CalendarEdit24, $"{wk.Title.Split('·')[0].Trim()} ist erst zu {wk.PlanPercent:0} % geplant",
                "Die Standardwoche füllt alle leeren Felder; danach prüfst du im Wochenplan nach.", "Standardwoche übernehmen", StandardWeek(m)));
            break;   // nur die nächste unvollständige Woche vorschlagen
        }

        for (var w = 0; w < 4; w++)
        {
            if (!Meaningful(w)) continue;
            var warnings = results[w].Where(r => r.Severity == CheckSeverity.Warning).ToList();
            if (warnings.Count == 0) continue;
            var m = monday.AddDays(7 * w);
            Actions.Add(new ActionItem(Palette.Warn, SymbolRegular.Warning24, $"KW {WeekMath.IsoWeek(m)}: {warnings.Sum(r => r.Count)} Hinweise zum Anschauen",
                string.Join(" · ", warnings.Select(r => $"{r.Title} {r.Count}")), "Im Plan öffnen", ToWeek(m), DetailsFor(m, warnings, 4)));
            if (Actions.Count >= 8) break;
        }

        if (alarms.Count > 0)
            Actions.Add(new ActionItem(Palette.Error, SymbolRegular.DataBarVertical24, $"{alarms.Count} Stundenkonto/-konten über der Alarmschwelle",
                string.Join(" · ", alarms.Take(3).Select(a => $"{a.Employee.DisplayName} {(a.Balance > 0 ? "+" : "")}{a.Balance:0.#} Std")), "Abbauplan ansehen", ToPage("evaluation")));
        else if (warns.Count > 0)
            Actions.Add(new ActionItem(Palette.Warn, SymbolRegular.DataBarVertical24, $"{warns.Count} Stundenkonto/-konten auffällig",
                string.Join(" · ", warns.Take(3).Select(a => $"{a.Employee.DisplayName} {(a.Balance > 0 ? "+" : "")}{a.Balance:0.#} Std")), "Auswertung öffnen", ToPage("evaluation")));

        if (sundayRisk.Count > 0)
            Actions.Add(new ActionItem(Palette.Warn, SymbolRegular.CalendarCancel24, $"Sonntagsruhe gefährdet bei {sundayRisk.Count} Person(en)",
                $"Mindestens {cfg.MinFreeSundays} freie Sonntage im Jahr sind Pflicht (ArbZG §11).", "Fairness ansehen", ToPage("evaluation")));

        // ---- Fristen: Probezeit/Befristung, ablaufende Qualifikationen, Verdienstgrenzen
        var milestones = ContractRules.Milestones(yearEmployees, today);
        if (milestones.Count > 0)
            Actions.Add(new ActionItem(Palette.Warn, SymbolRegular.CalendarClock24, $"{milestones.Count} Frist(en) bei Mitarbeitern in den nächsten 45 Tagen",
                string.Join(" · ", milestones.Take(3).Select(m => $"{m.Employee.DisplayName}: {m.Text}")), "Mitarbeiter öffnen", ToPage("employees")));

        List<(string Who, string Skill, DateOnly On)> expiring;
        await using (var db2 = await _dbFactory.CreateDbContextAsync())
        {
            var limit = today.AddDays(60);
            var raw = await (from l in db2.EmployeeSkills.AsNoTracking()
                             join e in db2.Employees.AsNoTracking() on l.EmployeeId equals e.Id
                             join s in db2.Skills.AsNoTracking() on l.SkillId equals s.Id
                             where e.BranchId == _branch.Id && e.IsActive && l.ExpiresOn != null && l.ExpiresOn <= limit
                             orderby l.ExpiresOn
                             select new { e.Salutation, e.LastName, Skill = s.Name, On = l.ExpiresOn!.Value }).ToListAsync();
            expiring = [.. raw.Select(r => ($"{r.Salutation} {r.LastName}".Trim(), r.Skill, r.On))];
        }
        if (expiring.Count > 0)
        {
            var expired = expiring.Count(x => x.On < today);
            Actions.Add(new ActionItem(expired > 0 ? Palette.Error : Palette.Warn, SymbolRegular.Certificate24,
                expired > 0 ? $"{expired} Qualifikation(en) abgelaufen, {expiring.Count - expired} laufen bald ab" : $"{expiring.Count} Qualifikation(en) laufen in 60 Tagen ab",
                string.Join(" · ", expiring.Take(3).Select(x => $"{x.Who}: {x.Skill} {(x.On < today ? "seit" : "bis")} {x.On:dd.MM.}")), "Fähigkeiten öffnen", ToPage("skills")));
        }

        var monthFrom = new DateOnly(today.Year, today.Month, 1);
        var monthTo = monthFrom.AddMonths(1).AddDays(-1);
        if (yearEmployees.Any(e => e.MonthlyEarningsLimit > 0))
        {
            var monthAssignments = await _weeks.LoadRangeActualAsync(_branch.Id, monthFrom, monthTo);
            var contracts = await _weeks.LoadContractsAsync(_branch.Id);
            var over = Earnings.ForMonth(yearEmployees, monthAssignments, cfg, today, (e, d) => ContractRules.At(e, contracts, d).HourlyRate)
                .Where(x => x.ProjectedExceeded).ToList();
            if (over.Count > 0)
                Actions.Add(new ActionItem(Palette.Warn, SymbolRegular.Money24, $"{over.Count} Verdienstgrenze(n) in diesem Monat gefährdet",
                    string.Join(" · ", over.Take(3).Select(x => $"{x.Employee.DisplayName}: {x.Projected:N0} von {x.Limit:N0} €")), "Abrechnung öffnen", ToPage("pay")));
        }

        AllGood = Actions.Count == 0;
        _notifier.Notify(Actions.Where(a => a.Accent == Palette.Error || a.Accent == Palette.Warn));

        // ---- Listen unten
        Accounts.Clear();
        foreach (var a in accounts.Where(a => a.Level != AccountLevel.Ok).OrderByDescending(a => Math.Abs(a.Balance)).Take(6))
            Accounts.Add(new SimpleLine(a.Employee.DisplayName, $"{(a.Balance > 0 ? "+" : "")}{a.Balance:0.#} Std"));

        Vacations.Clear();
        var until = today.AddDays(28);
        var vacDays = year.Where(a => a.Kind == AssignmentKind.Vacation && a.Date >= today && a.Date <= until).ToList();
        foreach (var g in vacDays.GroupBy(a => a.EmployeeId).OrderBy(g => g.Min(a => a.Date)).Take(8))
        {
            var dates = g.Select(a => a.Date).OrderBy(x => x).ToList();
            var start = dates[0]; var prev = start; var parts = new List<string>();
            foreach (var x in dates.Skip(1).Append(DateOnly.MaxValue))
            {
                if (x != DateOnly.MaxValue && x.DayNumber - prev.DayNumber <= 1) { prev = x; continue; }
                parts.Add(start == prev ? $"{start:dd.MM.}" : $"{start:dd.MM.}–{prev:dd.MM.}");
                start = x; prev = x;
            }
            if (byId.TryGetValue(g.Key, out var emp)) Vacations.Add(new SimpleLine(emp.DisplayName, string.Join(", ", parts)));
        }
    }
}
