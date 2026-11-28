using Pepout.App.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public record CheckChip(string Text, Brush Status);

/// <summary>Ein Urlaubsantrag als Karte mit Prüfergebnis.</summary>
public partial class RequestRow(VacationRequest request, string name, string initial, int sectionIndex) : ObservableObject
{
    public VacationRequest Request { get; } = request;
    public string Name { get; } = name;
    public string Initial { get; } = initial;
    public Brush DeptBrush { get; } = Palette.DeptBrush(sectionIndex);
    public string Period => Request.From == Request.To ? $"{Request.From:ddd dd.MM.yyyy}" : $"{Request.From:dd.MM.} – {Request.To:dd.MM.yyyy}";
    public string Note => Request.Note;
    public bool HasNote => !string.IsNullOrWhiteSpace(Request.Note);
    public bool IsOpen => Request.Status == VacationStatus.Open;
    public bool IsDecided => Request.Status != VacationStatus.Open;
    public string StatusText => Request.Status switch { VacationStatus.Approved => "genehmigt", VacationStatus.Rejected => "abgelehnt", _ => "offen" };
    public Brush StatusBrush => Request.Status switch { VacationStatus.Approved => Palette.Ok, VacationStatus.Rejected => Palette.Error, _ => Palette.Warn };

    [ObservableProperty] private int _days;
    [ObservableProperty] private bool _hasProblem;
    [ObservableProperty] private IReadOnlyList<CheckChip> _chips = [];
    /// <summary>Auswirkung auf die Besetzung, eine Zeile je Befund.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasImpact))] private string _impactText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAlternatives))] private string _alternatives = "";
    [ObservableProperty] private Brush _impactBrush = Palette.Ok;
    public bool HasImpact => ImpactText.Length > 0;
    public bool HasAlternatives => Alternatives.Length > 0;
}

public partial class BlockRow(VacationBlock block) : ObservableObject
{
    public VacationBlock Block { get; } = block;
    public string Target { get => Block.Target; set => Block.Target = value; }
    public DateTime From { get => Block.From.ToDateTime(TimeOnly.MinValue); set => Block.From = DateOnly.FromDateTime(value); }
    public DateTime To { get => Block.To.ToDateTime(TimeOnly.MinValue); set => Block.To = DateOnly.FromDateTime(value); }
    public string Reason { get => Block.Reason; set => Block.Reason = value; }
    public int Days => Block.To.DayNumber - Block.From.DayNumber + 1;
}

/// <summary>Zeile der Monatsplanung: eine Person mit ihren Urlaubstagen.</summary>
public class VacationPlanRow(Employee employee, Dictionary<DateOnly, AssignmentKind> days, int entitlement, int taken, int sectionIndex, string section)
{
    public Employee Employee { get; } = employee;
    public Dictionary<DateOnly, AssignmentKind> Days { get; } = days;
    public int Entitlement { get; } = entitlement;
    public int Taken { get; } = taken;
    public int Rest => Entitlement - Taken;
    public int SectionIndex { get; } = sectionIndex;
    public string Section { get; } = section;
}

/// <summary>Zeile der Jahresübersicht: Urlaubstage je Kalenderwoche.</summary>
public class VacationYearRow(Employee employee, int[] vacation, int[] sick, int entitlement, int taken, int sectionIndex, string section)
{
    public Employee Employee { get; } = employee;
    public int[] Vacation { get; } = vacation;
    public int[] Sick { get; } = sick;
    public int Entitlement { get; } = entitlement;
    public int Taken { get; } = taken;
    public int Rest => Entitlement - Taken;
    public int SectionIndex { get; } = sectionIndex;
    public string Section { get; } = section;
}

/// <summary>Urlaub: planen (Monat/Jahr), Anträge prüfen und genehmigen, Sperren pflegen. Genehmigter Urlaub erscheint im Wochenplan.</summary>
public partial class VacationViewModel(IDbContextFactory<PepoutDbContext> dbFactory, WeekRepository weeks, BranchContext branch)
    : ObservableObject, IPage
{
    private static readonly CultureInfo De = new("de-DE");
    private bool _suppressPreview;

    [ObservableProperty] private int _tab;          // 0 Planung, 1 Anträge, 2 Sperren
    [ObservableProperty] private int _viewMode;     // 0 Monat, 1 Jahr
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private int _openCount;

    // ------------------------------------------------------------------ Anträge
    public ObservableCollection<RequestRow> OpenRequests { get; } = [];
    public ObservableCollection<RequestRow> DecidedRequests { get; } = [];
    public ObservableCollection<Employee> Employees { get; } = [];
    [ObservableProperty] private Employee? _formEmployee;
    [ObservableProperty] private DateTime _formFrom = DateTime.Today;
    [ObservableProperty] private DateTime _formTo = DateTime.Today;
    [ObservableProperty] private string _formNote = "";
    [ObservableProperty] private IReadOnlyList<CheckChip> _previewChips = [];
    [ObservableProperty] private string _previewImpact = "";
    [ObservableProperty] private string _previewTitle = "";

    partial void OnFormEmployeeChanged(Employee? value) => _ = RefreshPreviewAsync();
    partial void OnFormFromChanged(DateTime value)
    {
        if (FormTo < value) { _suppressPreview = true; FormTo = value; _suppressPreview = false; }
        _ = RefreshPreviewAsync();
    }
    partial void OnFormToChanged(DateTime value) { if (!_suppressPreview) _ = RefreshPreviewAsync(); }

    // ------------------------------------------------------------------ Planung
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MonthTitle)), NotifyPropertyChangedFor(nameof(YearTitle))]
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public BranchConfig Config => branch.Config;
    public int MaxParallel => branch.Config.MaxVacationParallel;
    public string MonthTitle => Month.ToString("MMMM yyyy", De);
    public string YearTitle => Month.Year.ToString();
    public IReadOnlyList<VacationPlanRow> PlanRows { get; private set; } = [];
    public IReadOnlyList<VacationYearRow> YearRows { get; private set; } = [];
    public IReadOnlyList<DateOnly> YearWeeks { get; private set; } = [];
    public int[] YearConcurrent { get; private set; } = [];
    public IReadOnlyList<VacationBlock> BlockList { get; private set; } = [];
    public IReadOnlyDictionary<DateOnly, string> Holidays { get; private set; } = new Dictionary<DateOnly, string>();
    public event Action? MonthRebuilt;

    // ------------------------------------------------------------------ Sperren
    public ObservableCollection<BlockRow> Blocks { get; } = [];
    public ObservableCollection<string> TargetOptions { get; } = [];
    [ObservableProperty] private string _blockTarget = "ALLE";
    [ObservableProperty] private DateTime _blockFrom = DateTime.Today;
    [ObservableProperty] private DateTime _blockTo = DateTime.Today;
    [ObservableProperty] private string _blockReason = "";

    public Task OnShownAsync() => LoadAllAsync();

    private async Task LoadAllAsync()
    {
        await LoadRequestsAsync();
        await LoadBlocksAsync();
        await LoadMonthAsync();
    }

    // ================================================================== Anträge

    private async Task<RequestCheck> CheckAsync(VacationRequest r, Employee emp)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var blocks = await db.VacationBlocks.AsNoTracking().Where(b => b.BranchId == branch.Id).ToListAsync();
        var others = await db.Assignments.AsNoTracking()
            .Where(a => a.Kind == AssignmentKind.Vacation && a.Date >= r.From && a.Date <= r.To && a.EmployeeId != emp.Id && a.Employee!.BranchId == branch.Id)
            .ToListAsync();
        var yearStart = new DateOnly(r.From.Year, 1, 1);
        var yearEnd = new DateOnly(r.From.Year, 12, 31);
        var own = await db.Assignments.CountAsync(a => a.EmployeeId == emp.Id && a.Kind == AssignmentKind.Vacation
                                                       && a.Date >= yearStart && a.Date <= yearEnd && (a.Date < r.From || a.Date > r.To));
        var dept = emp.DepartmentId is { } id ? (await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id))?.Name : null;
        return VacationRules.Check(r, emp, dept, blocks, others, own, branch.Config);
    }

    /// <summary>
    /// Prüft, ob an den Urlaubstagen noch genug Personal da wäre (Besetzung, Kasse, Abschluss, Fähigkeiten) und sucht bei Problemen
    /// ähnliche Zeiträume in den Nachbarwochen, die besser passen.
    /// </summary>
    private async Task<(VacationImpact Impact, string Alternatives)> ImpactAsync(VacationRequest r, Employee emp, RequestCheck check, bool withAlternatives)
    {
        var cfg = branch.Config;
        var staff = await weeks.LoadEmployeesAsync(branch.Id);
        var from = r.From.AddDays(withAlternatives ? -45 : 0);
        var to = r.To.AddDays(withAlternatives ? 45 : 0);
        var assignments = await weeks.LoadRangeAsync(branch.Id, from, to);
        var extras = await weeks.LoadExtrasAsync(branch.Id, from, to);

        // Der Antrag selbst steht, wenn genehmigt, schon als Urlaub im Plan; für die Prüfung zählt die Person ohnehin als abwesend.
        var impact = VacationImpactAnalyzer.Analyze(check.Counted, emp, staff, assignments, extras, cfg);
        if (impact.IsClear || !withAlternatives) return (impact, "");

        await using var db = await dbFactory.CreateDbContextAsync();
        var blocks = await db.VacationBlocks.AsNoTracking().Where(b => b.BranchId == branch.Id).ToListAsync();
        var deptName = emp.Department?.Name;

        int Score(DateOnly f, DateOnly t)
        {
            var days = VacationRules.CountedDays(f, t, cfg);
            if (days.Count == 0) return int.MaxValue;
            var others = assignments.Where(a => a.Kind == AssignmentKind.Vacation && a.EmployeeId != emp.Id && a.Date >= f && a.Date <= t).ToList();
            var c = VacationRules.Check(new VacationRequest { EmployeeId = emp.Id, From = f, To = t }, emp, deptName, blocks, others, 0, cfg);
            var i = VacationImpactAnalyzer.Analyze(c.Counted, emp, staff, assignments, extras, cfg);
            return (c.BlockMessage is null ? 0 : 1000) + c.OverLimit.Count * 5 + i.Issues.Count(x => x.Severity == CheckSeverity.Error) * 10 + i.Issues.Count(x => x.Severity == CheckSeverity.Warning);
        }

        var current = (check.BlockMessage is null ? 0 : 1000) + check.OverLimit.Count * 5
                      + impact.Issues.Count(x => x.Severity == CheckSeverity.Error) * 10 + impact.Issues.Count(x => x.Severity == CheckSeverity.Warning);
        var alts = VacationImpactAnalyzer.Alternatives(r.From, r.To, Score, current, DateOnly.FromDateTime(DateTime.Today));
        var text = alts.Count == 0 ? "" : "Besser passt: " + string.Join("  ·  ", alts.Select(a => a.From == a.To ? $"{a.From:dd.MM.yyyy}" : $"{a.From:dd.MM.}–{a.To:dd.MM.yyyy}"));
        return (impact, text);
    }

    private static IReadOnlyList<CheckChip> ImpactChip(VacationImpact i) =>
        i.IsClear ? [new CheckChip("Besetzung ok", Palette.Ok)]
        : [new CheckChip(i.HasErrors ? "Besetzung kritisch" : "Besetzung knapp", i.HasErrors ? Palette.Error : Palette.Warn)];

    private static IReadOnlyList<CheckChip> ChipsFor(RequestCheck c) =>
    [
        c.BlockMessage is null ? new CheckChip("keine Sperre", Palette.Ok) : new CheckChip($"Sperre {c.BlockMessage}", Palette.Error),
        c.OverLimit.Count == 0 ? new CheckChip("Limit eingehalten", Palette.Ok)
            : new CheckChip($"Limit überschritten ({string.Join(", ", c.OverLimit.Take(3).Select(d => d.ToString("dd.MM.")))}{(c.OverLimit.Count > 3 ? " …" : "")})", Palette.Warn),
        c.RestAfter >= 0 ? new CheckChip($"Resturlaub danach {c.RestAfter}", c.RestAfter <= 3 ? Palette.Warn : Palette.Ok)
            : new CheckChip($"Resturlaub fehlt ({-c.RestAfter})", Palette.Error),
    ];

    [RelayCommand]
    public async Task LoadRequestsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var employees = (await db.Employees.AsNoTracking().Include(e => e.Department)
            .Where(e => e.BranchId == branch.Id && e.IsActive).ToListAsync())
            .OrderBy(e => e.Department?.SortOrder ?? int.MaxValue).ThenBy(e => e.SortOrder).ThenBy(e => e.LastName).ToList();
        var sections = employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct().ToList();

        var keep = FormEmployee?.Id;
        Employees.Clear();
        foreach (var e in employees.OrderBy(e => e.LastName, StringComparer.CurrentCulture)) Employees.Add(e);
        FormEmployee = Employees.FirstOrDefault(e => e.Id == keep) ?? Employees.FirstOrDefault();

        var requests = await db.VacationRequests.AsNoTracking().Where(r => r.Employee!.BranchId == branch.Id).OrderBy(r => r.From).ToListAsync();
        OpenRequests.Clear();
        DecidedRequests.Clear();
        foreach (var r in requests)
        {
            var emp = employees.FirstOrDefault(e => e.Id == r.EmployeeId);
            if (emp is null) continue;
            var row = new RequestRow(r, emp.DisplayName,
                string.IsNullOrWhiteSpace(emp.LastName) ? "?" : emp.LastName.Trim()[..1].ToUpperInvariant(),
                sections.IndexOf(emp.Department?.Name ?? "Ohne Abteilung"));
            var check = await CheckAsync(r, emp);
            row.Days = check.Days;
            row.Chips = ChipsFor(check);
            row.HasProblem = check.HasProblems;
            if (r.Status == VacationStatus.Open)
            {
                var (impact, alternatives) = await ImpactAsync(r, emp, check, withAlternatives: true);
                row.Chips = [.. row.Chips, .. ImpactChip(impact)];
                row.ImpactText = string.Join("\n", impact.Lines);
                row.ImpactBrush = Palette.For(impact.Worst);
                row.Alternatives = alternatives;
                row.HasProblem |= impact.HasErrors;
            }
            if (r.Status == VacationStatus.Open) OpenRequests.Add(row); else DecidedRequests.Add(row);
        }
        OpenCount = OpenRequests.Count;
        await RefreshPreviewAsync();
    }

    /// <summary>Live-Vorprüfung, noch bevor der Antrag erfasst wird.</summary>
    private async Task RefreshPreviewAsync()
    {
        if (FormEmployee is null) { PreviewChips = []; PreviewTitle = ""; return; }
        var req = new VacationRequest { EmployeeId = FormEmployee.Id, From = DateOnly.FromDateTime(FormFrom), To = DateOnly.FromDateTime(FormTo) };
        var check = await CheckAsync(req, FormEmployee);
        PreviewTitle = check.Days == 0 ? "Keine Urlaubstage im Zeitraum (Ruhetage und Feiertage zählen nicht)" : $"{check.Days} Urlaubstag{(check.Days == 1 ? "" : "e")}";
        var (impact, _) = await ImpactAsync(req, FormEmployee, check, withAlternatives: false);
        PreviewChips = [.. ChipsFor(check), .. ImpactChip(impact)];
        PreviewImpact = string.Join("\n", impact.Lines);
    }

    [RelayCommand]
    private async Task AddRequestAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        if (FormEmployee is null) { Message = "Bitte eine Person wählen."; return; }
        var from = DateOnly.FromDateTime(FormFrom);
        var to = DateOnly.FromDateTime(FormTo);
        if (to < from) { Message = "„Bis“ liegt vor „Von“."; return; }
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.VacationRequests.Add(new VacationRequest { EmployeeId = FormEmployee.Id, From = from, To = to, Note = FormNote.Trim() });
            await db.SaveChangesAsync();
        }
        FormNote = "";
        Message = "Antrag erfasst – er wartet unter „Offen“ auf deine Entscheidung.";
        await LoadRequestsAsync();
    }

    [RelayCommand]
    private async Task ApproveAsync(RequestRow? row)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        if (row is null) return;
        var emp = Employees.FirstOrDefault(e => e.Id == row.Request.EmployeeId);
        if (emp is null) return;
        var check = await CheckAsync(row.Request, emp);
        var (impact, alternatives) = await ImpactAsync(row.Request, emp, check, withAlternatives: true);
        if (check.HasProblems || !impact.IsClear)
        {
            var text = new List<string>();
            if (check.HasProblems) text.Add(check.Summary);
            if (!impact.IsClear) text.Add("Auswirkung auf die Besetzung:\n  " + string.Join("\n  ", impact.Lines));
            if (alternatives.Length > 0) text.Add(alternatives);
            var ask = Dialogs.Show($"Die Prüfung meldet:\n{string.Join("\n\n", text)}\n\nTrotzdem genehmigen?", "Urlaub genehmigen",
                MessageBoxButton.YesNo, impact.HasErrors || check.HasProblems ? MessageBoxImage.Warning : MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes) return;
        }

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var req = await db.VacationRequests.FirstAsync(r => r.Id == row.Request.Id);
            req.Status = VacationStatus.Approved;
            var existing = await db.Assignments.Where(a => a.EmployeeId == emp.Id && a.Date >= req.From && a.Date <= req.To).ToListAsync();
            foreach (var date in check.Counted)
            {
                var a = existing.FirstOrDefault(x => x.Date == date);
                if (a is not null && a.Kind is AssignmentKind.Sick or AssignmentKind.School or AssignmentKind.Seminar) continue;
                if (a is null) db.Assignments.Add(a = new ShiftAssignment { EmployeeId = emp.Id, Date = date });
                a.Apply(new ShiftEntry(AssignmentKind.Vacation));
            }
            await db.SaveChangesAsync();
        }
        Message = $"Genehmigt: {check.Days} Urlaubstage von {emp.DisplayName} stehen jetzt im Wochenplan.";
        await LoadAllAsync();
    }

    private async Task RemoveVacationDaysAsync(VacationRequest r)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var days = VacationRules.CountedDays(r.From, r.To, branch.Config);
        var entries = await db.Assignments.Where(a => a.EmployeeId == r.EmployeeId && a.Kind == AssignmentKind.Vacation && days.Contains(a.Date)).ToListAsync();
        db.Assignments.RemoveRange(entries);
        await db.SaveChangesAsync();
    }

    [RelayCommand]
    private async Task RejectAsync(RequestRow? row)
    {
        if (row is null) return;
        if (row.Request.Status == VacationStatus.Approved) await RemoveVacationDaysAsync(row.Request);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.VacationRequests.FirstAsync(r => r.Id == row.Request.Id)).Status = VacationStatus.Rejected;
            await db.SaveChangesAsync();
        }
        Message = "Antrag abgelehnt.";
        await LoadAllAsync();
    }

    [RelayCommand]
    private async Task DeleteRequestAsync(RequestRow? row)
    {
        if (row is null) return;
        if (row.Request.Status == VacationStatus.Approved) await RemoveVacationDaysAsync(row.Request);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.VacationRequests.Remove(await db.VacationRequests.FirstAsync(r => r.Id == row.Request.Id));
            await db.SaveChangesAsync();
        }
        Message = "Antrag gelöscht.";
        await LoadAllAsync();
    }

    // ================================================================== Sperren

    [RelayCommand]
    public async Task LoadBlocksAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var blocks = await db.VacationBlocks.AsNoTracking().Where(b => b.BranchId == branch.Id).OrderBy(b => b.From).ToListAsync();
        Blocks.Clear();
        foreach (var b in blocks) Blocks.Add(new BlockRow(b));
        BlockList = blocks;

        var depts = await db.Departments.AsNoTracking().Where(d => d.BranchId == branch.Id).OrderBy(d => d.SortOrder).Select(d => d.Name).ToListAsync();
        TargetOptions.Clear();
        TargetOptions.Add("ALLE");
        foreach (var d in depts) TargetOptions.Add(d);
        foreach (var e in Employees.OrderBy(e => e.LastName)) TargetOptions.Add(e.DisplayName);
    }

    [RelayCommand]
    private async Task AddBlockAsync()
    {
        var from = DateOnly.FromDateTime(BlockFrom);
        var to = DateOnly.FromDateTime(BlockTo);
        if (to < from) { Message = "„Bis“ liegt vor „Von“."; return; }
        if (string.IsNullOrWhiteSpace(BlockTarget)) { Message = "Bitte ein Ziel wählen: ALLE, eine Abteilung oder eine Person."; return; }
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.VacationBlocks.Add(new VacationBlock { BranchId = branch.Id, Target = BlockTarget.Trim(), From = from, To = to, Reason = BlockReason.Trim() });
            await db.SaveChangesAsync();
        }
        BlockReason = "";
        Message = "Sperre angelegt – Anträge werden neu geprüft.";
        await LoadAllAsync();
    }

    [RelayCommand]
    private async Task SaveBlocksAsync()
    {
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.VacationBlocks.UpdateRange(Blocks.Select(b => b.Block));
            await db.SaveChangesAsync();
        }
        Message = "Sperren gespeichert – Anträge werden neu geprüft.";
        await LoadAllAsync();
    }

    [RelayCommand]
    private async Task DeleteBlockAsync(BlockRow? row)
    {
        if (row is null) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.VacationBlocks.Remove(await db.VacationBlocks.FirstAsync(b => b.Id == row.Block.Id));
            await db.SaveChangesAsync();
        }
        await LoadAllAsync();
    }

    // ================================================================== Planung

    [RelayCommand] private Task PrevMonthAsync() { Month = Month.AddMonths(-1); return LoadMonthAsync(); }
    [RelayCommand] private Task NextMonthAsync() { Month = Month.AddMonths(1); return LoadMonthAsync(); }
    [RelayCommand] private Task PrevYearAsync() { Month = Month.AddYears(-1); return LoadMonthAsync(); }
    [RelayCommand] private Task NextYearAsync() { Month = Month.AddYears(1); return LoadMonthAsync(); }
    [RelayCommand] private Task ThisMonthAsync() { Month = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1); return LoadMonthAsync(); }

    /// <summary>Aus der Jahresübersicht in den Monat dieser Woche springen.</summary>
    public Task OpenMonthAsync(DateOnly date)
    {
        Month = new DateOnly(date.Year, date.Month, 1);
        ViewMode = 0;
        return LoadMonthAsync();
    }

    public async Task LoadMonthAsync()
    {
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        var sections = employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct().ToList();
        var yearStart = new DateOnly(Month.Year, 1, 1);
        var yearEnd = new DateOnly(Month.Year, 12, 31);
        var year = await weeks.LoadRangeAsync(branch.Id, yearStart, yearEnd);
        var monthEnd = Month.AddMonths(1).AddDays(-1);

        string Sec(Employee e) => e.Department?.Name ?? "Ohne Abteilung";

        PlanRows = [.. employees.Select(e =>
        {
            var mine = year.Where(a => a.EmployeeId == e.Id).ToList();
            var days = mine.Where(a => a.Date >= Month && a.Date <= monthEnd && a.Kind is AssignmentKind.Vacation or AssignmentKind.Sick)
                .ToDictionary(a => a.Date, a => a.Kind);
            return new VacationPlanRow(e, days, e.VacationDays, mine.Count(a => a.Kind == AssignmentKind.Vacation), sections.IndexOf(Sec(e)), Sec(e));
        })];

        // Jahresübersicht: Wochen von der Woche des 1. Januar bis zur Woche des 31. Dezember
        var firstMonday = WeekMath.MondayOf(yearStart);
        var weekCount = (WeekMath.MondayOf(yearEnd).DayNumber - firstMonday.DayNumber) / 7 + 1;
        YearWeeks = [.. Enumerable.Range(0, weekCount).Select(i => firstMonday.AddDays(7 * i))];
        YearRows = [.. employees.Select(e =>
        {
            var vac = new int[weekCount];
            var sick = new int[weekCount];
            foreach (var a in year.Where(a => a.EmployeeId == e.Id))
            {
                var w = (WeekMath.MondayOf(a.Date).DayNumber - firstMonday.DayNumber) / 7;
                if (a.Kind == AssignmentKind.Vacation) vac[w]++;
                else if (a.Kind == AssignmentKind.Sick) sick[w]++;
            }
            return new VacationYearRow(e, vac, sick, e.VacationDays, vac.Sum(), sections.IndexOf(Sec(e)), Sec(e));
        })];
        var concurrent = new int[weekCount];
        foreach (var g in year.Where(a => a.Kind == AssignmentKind.Vacation).GroupBy(a => a.Date))
        {
            var w = (WeekMath.MondayOf(g.Key).DayNumber - firstMonday.DayNumber) / 7;
            concurrent[w] = Math.Max(concurrent[w], g.Count());
        }
        YearConcurrent = concurrent;

        Holidays = HolidayCalendar.For(Month.Year, branch.Config.State);
        await using (var db = await dbFactory.CreateDbContextAsync())
            BlockList = await db.VacationBlocks.AsNoTracking().Where(b => b.BranchId == branch.Id).ToListAsync();

        OnPropertyChanged(nameof(PlanRows));
        OnPropertyChanged(nameof(MaxParallel));
        MonthRebuilt?.Invoke();
    }

    /// <summary>
    /// Ziehen über mehrere Tage in der Monatsplanung: setzt oder entfernt Urlaub. Gesetzt wird nur an Verkaufstagen ohne Feiertag
    /// und nur dort, wo noch nichts anderes steht.
    /// </summary>
    public async Task SetRangeAsync(Employee employee, DateOnly from, DateOnly to, bool vacation)
    {
        var cfg = branch.Config;
        int changed = 0, skipped = 0;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var existing = await db.Assignments.Where(a => a.EmployeeId == employee.Id && a.Date >= from && a.Date <= to).ToListAsync();
            if (vacation)
            {
                var counted = VacationRules.CountedDays(from, to, cfg).ToHashSet();
                for (var d = from; d <= to; d = d.AddDays(1))
                {
                    if (!counted.Contains(d)) continue;   // Ruhetag oder Feiertag
                    var a = existing.FirstOrDefault(x => x.Date == d);
                    if (a is null) { db.Assignments.Add(new ShiftAssignment { EmployeeId = employee.Id, Date = d, Kind = AssignmentKind.Vacation }); changed++; }
                    else if (a.Kind == AssignmentKind.Vacation) continue;
                    else if (a.Kind is AssignmentKind.Free or AssignmentKind.Unplanned) { a.Apply(new ShiftEntry(AssignmentKind.Vacation)); changed++; }
                    else skipped++;
                }
            }
            else
            {
                var gone = existing.Where(a => a.Kind == AssignmentKind.Vacation).ToList();
                db.Assignments.RemoveRange(gone);
                changed = gone.Count;
            }
            await db.SaveChangesAsync();
        }
        Message = vacation
            ? (changed == 0 && skipped == 0 ? "An diesen Tagen gibt es keinen zählenden Urlaubstag (Ruhetag oder Feiertag)." :
               $"{changed} Urlaubstag(e) für {employee.DisplayName} gesetzt" + (skipped > 0 ? $", {skipped} Tag(e) übersprungen (dort steht schon eine Schicht oder Abwesenheit)." : "."))
            : $"{changed} Urlaubstag(e) von {employee.DisplayName} entfernt.";
        await LoadMonthAsync();
    }
}
