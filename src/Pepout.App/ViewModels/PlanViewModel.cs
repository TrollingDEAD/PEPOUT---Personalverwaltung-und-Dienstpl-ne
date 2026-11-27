using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class PlanViewModel(IDbContextFactory<PepoutDbContext> dbFactory, WeekRepository weeks, BranchContext branch)
    : ObservableObject, IPage
{
    private static readonly CultureInfo De = new("de-DE");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<ShiftType> _templates = [];
    private List<Employee> _employeeList = [];
    private Dictionary<int, Employee> _employees = [];
    private List<ShiftAssignment> _assignments = [];
    private WeekExtras _extras = WeekExtras.Empty;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))]
    private DateOnly _monday = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today));

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _showInsights = true;
    [ObservableProperty] private int _issueCount;

    public BranchConfig Config => branch.Config;
    public ObservableCollection<PlanRow> Rows { get; } = [];
    public ObservableCollection<CheckViewModel> Checks { get; } = [];
    public ObservableCollection<SlotRow> Slots { get; } = [];
    public CoverageCell[] Coverage { get; } = Enumerable.Range(0, 7).Select(_ => new CoverageCell()).ToArray();

    /// <summary>Wird ausgelöst, wenn sich die Zeilenstruktur ändert (Woche/Personal) – die View baut das Raster neu.</summary>
    public event Action? RowsRebuilt;

    /// <summary>Ein Prüfpunkt wurde angeklickt: View soll die Stelle im Raster anzeigen.</summary>
    public event Action<int?, DateOnly?>? FocusRequested;

    public string Title => $"KW {WeekMath.IsoWeek(Monday)}  ·  {Monday:dd.MM.} – {Monday.AddDays(6):dd.MM.yyyy}";
    public string DayName(int i) => De.DateTimeFormat.GetDayName(Monday.AddDays(i).DayOfWeek);
    public string DayDate(int i) => Monday.AddDays(i).ToString("dd.MM.yy");
    public string DayShort(int i) => $"{DayName(i)[..2]} {Monday.AddDays(i):dd.MM.}";
    public string[] DayHeads => Enumerable.Range(0, 7).Select(i => DayName(i)[..2]).ToArray();

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var data = await weeks.LoadAsync(branch.Id, Monday);
            _templates = [.. data.Templates];
            _employeeList = [.. data.Employees];
            _employees = _employeeList.ToDictionary(e => e.Id);
            _assignments = [.. data.Assignments];
            _extras = data.Extras;

            Rows.Clear();
            string? section = null;
            foreach (var emp in _employeeList)
            {
                var dept = emp.Department?.Name ?? "Ohne Abteilung";
                if (dept != section)
                {
                    section = dept;
                    Rows.Add(new PlanRow(this, null, dept));
                }
                var row = new PlanRow(this, emp, emp.DisplayName);
                row.LoadNote(data.Notes.GetValueOrDefault(emp.Id, ""));
                row.Cells = Enumerable.Range(0, 7).Select(i =>
                {
                    var date = Monday.AddDays(i);
                    var cell = new DayCell(this, row, date);
                    var a = _assignments.FirstOrDefault(x => x.EmployeeId == emp.Id && x.Date == date);
                    cell.SetEntry(a?.ToEntry() ?? ShiftEntry.Unplanned);
                    return cell;
                }).ToArray();
                Rows.Add(row);
            }

            Recompute();
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(DayHeads));
            OnPropertyChanged(nameof(Config));
        }
        finally { _gate.Release(); }
        RowsRebuilt?.Invoke();
    }

    [RelayCommand] private Task PrevWeekAsync() { Monday = Monday.AddDays(-7); return LoadAsync(); }
    [RelayCommand] private Task NextWeekAsync() { Monday = Monday.AddDays(7); return LoadAsync(); }
    [RelayCommand] private Task TodayAsync() { Monday = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today)); return LoadAsync(); }

    [RelayCommand]
    private void GoTo(CheckItem? item)
    {
        if (item is not null) FocusRequested?.Invoke(item.EmployeeId, item.Date);
    }

    /// <summary>Einsatz-Assistent: wer kann diese Lücke füllen?</summary>
    public IReadOnlyList<Candidate> FindReplacements(Gap gap, int? excludeEmployeeId = null) =>
        ReplacementFinder.Find(gap, new WeekContext(Monday, Config, _employeeList, _assignments, _extras), excludeEmployeeId);

    /// <summary>Trägt den vorgeschlagenen Dienst für eine Person ein.</summary>
    public async Task AssignAsync(Candidate candidate, DateOnly date)
    {
        var row = Rows.FirstOrDefault(r => r.Employee?.Id == candidate.Employee.Id);
        var cell = row?.Cells.FirstOrDefault(c => c.Date == date);
        if (cell is null) return;
        cell.SetEntry(candidate.Proposed);
        await CommitAsync(cell, candidate.Proposed);
        Message = $"{candidate.Employee.DisplayName} am {date:dd.MM.} eingeplant: {ShiftParser.Format(candidate.Proposed)}";
    }

    /// <summary>Füllt leere Felder dieser Woche mit der Standardwoche (A, B oder automatisch nach Kalenderwoche).</summary>
    public async Task ApplyStandardWeekAsync(string? variant)
    {
        variant ??= WeekMath.IsoWeek(Monday) % 2 == 1 ? "A" : "B";
        int added = 0;
        await _gate.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var ids = _employeeList.Select(e => e.Id).ToList();
            var entries = await db.StandardWeek.AsNoTracking().Where(s => s.Variant == variant && ids.Contains(s.EmployeeId)).ToListAsync();
            var taken = _assignments.Select(a => (a.EmployeeId, a.Date)).ToHashSet();
            foreach (var s in entries.Where(s => s.Kind != AssignmentKind.Unplanned))
            {
                var date = Monday.AddDays(s.Day);
                if (!taken.Add((s.EmployeeId, date))) continue;
                var a = new ShiftAssignment { EmployeeId = s.EmployeeId, Date = date };
                a.Apply(s.ToEntry());
                db.Assignments.Add(a);
                added++;
            }
            await db.SaveChangesAsync();
        }
        finally { _gate.Release(); }
        Message = added == 0
            ? $"Standardwoche {variant}: nichts einzutragen (leer oder alles schon geplant)"
            : $"Standardwoche {variant}: {added} Einträge übernommen";
        await LoadAsync();
    }

    /// <summary>Übernimmt die Vorwoche in alle noch leeren Felder dieser Woche.</summary>
    [RelayCommand]
    private async Task CopyPreviousWeekAsync()
    {
        await _gate.WaitAsync();
        int copied = 0;
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var from = Monday.AddDays(-7);
            var prev = await db.Assignments.AsNoTracking().Where(a => a.Date >= from && a.Date < Monday).ToListAsync();
            var taken = _assignments.Select(a => (a.EmployeeId, a.Date)).ToHashSet();
            foreach (var p in prev.Where(p => _employees.ContainsKey(p.EmployeeId)))
            {
                var date = p.Date.AddDays(7);
                if (!taken.Add((p.EmployeeId, date))) continue;
                var n = new ShiftAssignment { EmployeeId = p.EmployeeId, Date = date };
                n.Apply(p.ToEntry());
                db.Assignments.Add(n);
                copied++;
            }
            await db.SaveChangesAsync();
        }
        finally { _gate.Release(); }
        Message = $"{copied} Einträge aus der Vorwoche übernommen";
        await LoadAsync();
    }

    public void TryEdit(DayCell cell, string value)
    {
        var entry = ShiftParser.Parse(value, _templates);
        if (entry is null)
        {
            Message = $"„{value}“ nicht erkannt. Beispiele: 9:30-18:00, 1, 2, u, k, frei, s, sem, d";
            cell.RefreshText();
            return;
        }
        Message = "";
        cell.SetEntry(entry);
        cell.RefreshText();
        _ = CommitAsync(cell, entry);
    }

    private async Task CommitAsync(DayCell cell, ShiftEntry entry)
    {
        await _gate.WaitAsync();
        try
        {
            var empId = cell.Row.Employee!.Id;
            await using var db = await dbFactory.CreateDbContextAsync();
            var existing = await db.Assignments.FirstOrDefaultAsync(a => a.EmployeeId == empId && a.Date == cell.Date);
            if (entry.Kind == AssignmentKind.Unplanned)
            {
                if (existing is not null) db.Assignments.Remove(existing);
            }
            else
            {
                if (existing is null)
                {
                    existing = new ShiftAssignment { EmployeeId = empId, Date = cell.Date };
                    db.Assignments.Add(existing);
                }
                existing.Apply(entry);
            }
            await db.SaveChangesAsync();

            _assignments.RemoveAll(a => a.EmployeeId == empId && a.Date == cell.Date);
            if (entry.Kind != AssignmentKind.Unplanned)
            {
                var copy = new ShiftAssignment { EmployeeId = empId, Date = cell.Date };
                copy.Apply(entry);
                _assignments.Add(copy);
            }
            Recompute();
        }
        catch (Exception ex)
        {
            Message = "Speichern fehlgeschlagen: " + ex.Message;
        }
        finally { _gate.Release(); }
    }

    public async void NoteChanged(PlanRow row)
    {
        await _gate.WaitAsync();
        try
        {
            var empId = row.Employee!.Id;
            await using var db = await dbFactory.CreateDbContextAsync();
            var n = await db.WeekNotes.FirstOrDefaultAsync(x => x.EmployeeId == empId && x.WeekStart == Monday);
            if (string.IsNullOrWhiteSpace(row.Note)) { if (n is not null) db.WeekNotes.Remove(n); }
            else
            {
                if (n is null) db.WeekNotes.Add(n = new WeekNote { EmployeeId = empId, WeekStart = Monday });
                n.Text = row.Note;
            }
            await db.SaveChangesAsync();
        }
        catch (Exception ex) { Message = "Speichern fehlgeschlagen: " + ex.Message; }
        finally { _gate.Release(); }
    }

    private void Recompute()
    {
        var cfg = Config;
        var byEmployee = _assignments.ToLookup(a => a.EmployeeId);
        foreach (var row in Rows.Where(r => !r.IsHeader))
        {
            var soll = row.Employee!.WeeklyHours;
            var hours = WeekHours.Calculate(byEmployee[row.Employee.Id].Select(a => a.ToEntry()), soll);
            row.WeekHoursText = hours == 0 ? "" : hours.ToString("0.00", De);
            var delta = hours - soll;
            row.DeltaText = soll <= 0 ? "" : (delta > 0 ? "+" : "") + delta.ToString("0.00", De);
            foreach (var c in row.Cells) c.Violation = null;
        }

        // Wochen-Check
        var results = WeekChecker.Run(new WeekContext(Monday, cfg, _employeeList, _assignments, _extras));
        if (Checks.Count != results.Count || !Checks.Select(c => c.Key).SequenceEqual(results.Select(r => r.Key)))
        {
            Checks.Clear();
            foreach (var r in results) Checks.Add(new CheckViewModel(r.Key));
        }
        for (var i = 0; i < results.Count; i++) Checks[i].Update(results[i]);
        IssueCount = results.Where(r => r.Severity != CheckSeverity.Ok).Sum(r => r.Count);

        var rowByEmp = Rows.Where(r => !r.IsHeader).ToDictionary(r => r.Employee!.Id);
        foreach (var item in results.Where(r => r.Key != "staffing").SelectMany(r => r.Items))
        {
            if (item.EmployeeId is not { } id || item.Date is not { } date || !rowByEmp.TryGetValue(id, out var row)) continue;
            var cell = row.Cells[date.DayNumber - Monday.DayNumber];
            cell.Violation = cell.Violation is null ? item.Text : cell.Violation + "\n" + item.Text;
        }

        // Besetzung je Halbstunde gegen die Mindestbesetzung
        var slots = SlotCoverage.Slots(cfg);
        var counts = SlotCoverage.Count(Monday, _assignments, _employees, cfg);
        Slots.Clear();
        for (var i = 0; i < slots.Count; i++)
        {
            Slots.Add(new SlotRow
            {
                Time = slots[i].ToString("HH\\:mm"),
                Cells = Enumerable.Range(0, 7).Select(d =>
                {
                    var min = cfg.MinStaff[d];
                    return new SlotCell
                    {
                        Text = min <= 0 ? "" : counts[d][i].ToString(),
                        Fill = min <= 0 ? Brushes.Transparent : counts[d][i] < min ? Palette.Error : Palette.Ok,
                    };
                }).ToArray(),
            });
        }

        for (var i = 0; i < 7; i++)
        {
            var c = CoverageCalculator.For(Monday.AddDays(i), _assignments, _employees, cfg);
            Coverage[i].Early = c.Early;
            Coverage[i].Mid = c.Mid;
            Coverage[i].Late = c.Late;
            Coverage[i].Vacation = _assignments.Count(a => a.Date == Monday.AddDays(i) && a.Kind == AssignmentKind.Vacation);
        }
    }
}
