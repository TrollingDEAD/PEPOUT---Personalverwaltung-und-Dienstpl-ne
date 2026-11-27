using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class RequestRow(VacationRequest request, string name) : ObservableObject
{
    public VacationRequest Request { get; } = request;
    public string Name { get; } = name;
    public string Period => Request.From == Request.To ? $"{Request.From:dd.MM.yyyy}" : $"{Request.From:dd.MM.yyyy} – {Request.To:dd.MM.yyyy}";
    public string StatusText => Request.Status switch { VacationStatus.Approved => "genehmigt", VacationStatus.Rejected => "abgelehnt", _ => "offen" };
    public string Note => Request.Note;

    [ObservableProperty] private int _days;
    [ObservableProperty] private string _checkText = "";
    [ObservableProperty] private bool _hasProblem;
    [ObservableProperty] private string _restText = "";

    public void RefreshStatus() => OnPropertyChanged(nameof(StatusText));
}

public partial class BlockRow(VacationBlock block) : ObservableObject
{
    public VacationBlock Block { get; } = block;
    public string Target { get => Block.Target; set => Block.Target = value; }
    public DateTime From { get => Block.From.ToDateTime(TimeOnly.MinValue); set => Block.From = DateOnly.FromDateTime(value); }
    public DateTime To { get => Block.To.ToDateTime(TimeOnly.MinValue); set => Block.To = DateOnly.FromDateTime(value); }
    public string Reason { get => Block.Reason; set => Block.Reason = value; }
}

/// <summary>Zeile der Monatsplanung: eine Person mit ihren Urlaubstagen.</summary>
public class VacationPlanRow(Employee employee, Dictionary<DateOnly, AssignmentKind> days, int entitlement, int taken)
{
    public Employee Employee { get; } = employee;
    public Dictionary<DateOnly, AssignmentKind> Days { get; } = days;
    public int Entitlement { get; } = entitlement;
    public int Taken { get; } = taken;
    public int Rest => Entitlement - Taken;
}

/// <summary>Urlaub: Anträge prüfen und genehmigen, Monatsplanung, Sperren. Genehmigter Urlaub erscheint im Wochenplan.</summary>
public partial class VacationViewModel(IDbContextFactory<PepoutDbContext> dbFactory, WeekRepository weeks, BranchContext branch)
    : ObservableObject, IPage
{
    private static readonly CultureInfo De = new("de-DE");

    // Anträge
    public ObservableCollection<RequestRow> Requests { get; } = [];
    public ObservableCollection<Employee> Employees { get; } = [];
    [ObservableProperty] private RequestRow? _selectedRequest;
    [ObservableProperty] private Employee? _formEmployee;
    [ObservableProperty] private DateTime _formFrom = DateTime.Today;
    [ObservableProperty] private DateTime _formTo = DateTime.Today;
    [ObservableProperty] private string _formNote = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private int _openCount;

    // Planung
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MonthTitle))] private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    public int MaxParallel => branch.Config.MaxVacationParallel;
    public string MonthTitle => Month.ToString("MMMM yyyy", De);
    public IReadOnlyList<VacationPlanRow> PlanRows { get; private set; } = [];
    public IReadOnlyList<VacationBlock> BlockList { get; private set; } = [];
    public IReadOnlyDictionary<DateOnly, string> Holidays { get; private set; } = new Dictionary<DateOnly, string>();
    public event Action? MonthRebuilt;

    // Sperren
    public ObservableCollection<BlockRow> Blocks { get; } = [];
    [ObservableProperty] private BlockRow? _selectedBlock;

    public Task OnShownAsync() => LoadAllAsync();

    private async Task LoadAllAsync()
    {
        await LoadRequestsAsync();
        await LoadBlocksAsync();
        await LoadMonthAsync();
    }

    // ------------------------------------------------------------------ Anträge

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

    [RelayCommand]
    public async Task LoadRequestsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var employees = await db.Employees.AsNoTracking().Where(e => e.BranchId == branch.Id && e.IsActive).ToListAsync();
        Employees.Clear();
        foreach (var e in employees.OrderBy(e => e.LastName)) Employees.Add(e);
        FormEmployee ??= Employees.FirstOrDefault();

        var requests = await db.VacationRequests.AsNoTracking().Where(r => r.Employee!.BranchId == branch.Id)
            .OrderBy(r => r.Status).ThenBy(r => r.From).ToListAsync();
        Requests.Clear();
        foreach (var r in requests)
        {
            var emp = employees.FirstOrDefault(e => e.Id == r.EmployeeId);
            if (emp is null) continue;
            var row = new RequestRow(r, emp.DisplayName);
            var check = await CheckAsync(r, emp);
            row.Days = check.Days;
            row.RestText = check.RestAfter.ToString();
            row.HasProblem = check.HasProblems && r.Status != VacationStatus.Rejected;
            row.CheckText = r.Status == VacationStatus.Rejected ? "" : check.Summary;
            Requests.Add(row);
        }
        OpenCount = requests.Count(r => r.Status == VacationStatus.Open);
    }

    [RelayCommand]
    private async Task AddRequestAsync()
    {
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
        Message = "Antrag erfasst und geprüft.";
        await LoadRequestsAsync();
    }

    [RelayCommand]
    private async Task ApproveAsync()
    {
        if (SelectedRequest is not { } row) return;
        var emp = Employees.FirstOrDefault(e => e.Id == row.Request.EmployeeId);
        if (emp is null) return;
        var check = await CheckAsync(row.Request, emp);
        if (check.HasProblems)
        {
            var ask = MessageBox.Show($"Die Prüfung meldet:\n{check.Summary}\n\nTrotzdem genehmigen?", "Urlaub genehmigen",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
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
        Message = $"Genehmigt: {check.Days} Urlaubstage sind jetzt im Wochenplan eingetragen.";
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
    private async Task RejectAsync()
    {
        if (SelectedRequest is not { } row) return;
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
    private async Task DeleteRequestAsync()
    {
        if (SelectedRequest is not { } row) return;
        if (row.Request.Status == VacationStatus.Approved) await RemoveVacationDaysAsync(row.Request);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.VacationRequests.Remove(await db.VacationRequests.FirstAsync(r => r.Id == row.Request.Id));
            await db.SaveChangesAsync();
        }
        Message = "Antrag gelöscht.";
        await LoadAllAsync();
    }

    // ------------------------------------------------------------------ Sperren

    [RelayCommand]
    public async Task LoadBlocksAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var blocks = await db.VacationBlocks.AsNoTracking().Where(b => b.BranchId == branch.Id).OrderBy(b => b.From).ToListAsync();
        Blocks.Clear();
        foreach (var b in blocks) Blocks.Add(new BlockRow(b));
        BlockList = blocks;
    }

    [RelayCommand]
    private async Task AddBlockAsync()
    {
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            db.VacationBlocks.Add(new VacationBlock { BranchId = branch.Id, Target = "ALLE", From = today, To = today, Reason = "" });
            await db.SaveChangesAsync();
        }
        await LoadBlocksAsync();
    }

    [RelayCommand]
    private async Task SaveBlocksAsync()
    {
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.VacationBlocks.UpdateRange(Blocks.Select(b => b.Block));
            await db.SaveChangesAsync();
        }
        Message = "Sperren gespeichert. Anträge werden neu geprüft.";
        await LoadAllAsync();
    }

    [RelayCommand]
    private async Task DeleteBlockAsync()
    {
        if (SelectedBlock is null) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.VacationBlocks.Remove(await db.VacationBlocks.FirstAsync(b => b.Id == SelectedBlock.Block.Id));
            await db.SaveChangesAsync();
        }
        await LoadAllAsync();
    }

    // ------------------------------------------------------------------ Monatsplanung

    [RelayCommand] private Task PrevMonthAsync() { Month = Month.AddMonths(-1); return LoadMonthAsync(); }
    [RelayCommand] private Task NextMonthAsync() { Month = Month.AddMonths(1); return LoadMonthAsync(); }

    public async Task LoadMonthAsync()
    {
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        var yearStart = new DateOnly(Month.Year, 1, 1);
        var yearEnd = new DateOnly(Month.Year, 12, 31);
        var year = await weeks.LoadRangeAsync(branch.Id, yearStart, yearEnd);
        var monthEnd = Month.AddMonths(1).AddDays(-1);

        PlanRows = [.. employees.Select(e =>
        {
            var mine = year.Where(a => a.EmployeeId == e.Id).ToList();
            var days = mine.Where(a => a.Date >= Month && a.Date <= monthEnd && a.Kind is AssignmentKind.Vacation or AssignmentKind.Sick)
                .ToDictionary(a => a.Date, a => a.Kind);
            return new VacationPlanRow(e, days, e.VacationDays, mine.Count(a => a.Kind == AssignmentKind.Vacation));
        })];
        Holidays = HolidayCalendar.For(Month.Year, branch.Config.State);
        await using (var db = await dbFactory.CreateDbContextAsync())
            BlockList = await db.VacationBlocks.AsNoTracking().Where(b => b.BranchId == branch.Id).ToListAsync();
        OnPropertyChanged(nameof(PlanRows));
        MonthRebuilt?.Invoke();
    }

    /// <summary>Klick in die Monatsplanung: Urlaub setzen oder entfernen.</summary>
    public async Task ToggleDayAsync(Employee employee, DateOnly date)
    {
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var a = await db.Assignments.FirstOrDefaultAsync(x => x.EmployeeId == employee.Id && x.Date == date);
            if (a is null) db.Assignments.Add(new ShiftAssignment { EmployeeId = employee.Id, Date = date, Kind = AssignmentKind.Vacation });
            else if (a.Kind == AssignmentKind.Vacation) db.Assignments.Remove(a);
            else if (a.Kind is AssignmentKind.Free or AssignmentKind.Unplanned) a.Apply(new ShiftEntry(AssignmentKind.Vacation));
            else { Message = "An diesem Tag steht schon eine Schicht oder Abwesenheit. Bitte im Wochenplan ändern."; return; }
            await db.SaveChangesAsync();
        }
        await LoadMonthAsync();
    }
}
