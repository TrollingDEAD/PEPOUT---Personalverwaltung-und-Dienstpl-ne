using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Core.Rules;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class PlanViewModel(IDbContextFactory<PepoutDbContext> dbFactory) : ObservableObject
{
    private static readonly CultureInfo De = new("de-DE");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<ShiftType> _templates = [];
    private Dictionary<int, Employee> _employees = [];
    private List<ShiftAssignment> _assignments = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))]
    private DateOnly _monday = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today));

    [ObservableProperty] private string _message = "";

    public ObservableCollection<PlanRow> Rows { get; } = [];
    public ObservableCollection<string> Violations { get; } = [];
    public CoverageCell[] Coverage { get; } = Enumerable.Range(0, 7).Select(_ => new CoverageCell()).ToArray();

    /// <summary>Wird ausgelöst, wenn sich die Zeilenstruktur ändert (Woche/Personal) – die View baut das Raster neu.</summary>
    public event Action? RowsRebuilt;

    public bool HasViolations => Violations.Count > 0;

    public string Title => $"KW {WeekMath.IsoWeek(Monday)}  ·  {Monday:dd.MM.} – {Monday.AddDays(6):dd.MM.yyyy}";
    public string DayName(int i) => De.DateTimeFormat.GetDayName(Monday.AddDays(i).DayOfWeek);
    public string DayDate(int i) => Monday.AddDays(i).ToString("dd.MM.yy");
    public string DayShort(int i) => $"{DayName(i)[..2]} {Monday.AddDays(i):dd.MM.}";

    [RelayCommand]
    public async Task LoadAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            _templates = await db.ShiftTypes.AsNoTracking().ToListAsync();

            var emps = (await db.Employees.AsNoTracking().Include(e => e.Department)
                    .Where(e => e.IsActive).ToListAsync())
                .OrderBy(e => e.Department?.SortOrder ?? int.MaxValue)
                .ThenBy(e => e.SortOrder).ThenBy(e => e.LastName, StringComparer.CurrentCulture)
                .ToList();
            _employees = emps.ToDictionary(e => e.Id);

            var end = Monday.AddDays(6);
            _assignments = await db.Assignments.AsNoTracking().Where(a => a.Date >= Monday && a.Date <= end).ToListAsync();
            var notes = await db.WeekNotes.AsNoTracking().Where(n => n.WeekStart == Monday).ToDictionaryAsync(n => n.EmployeeId, n => n.Text);

            Rows.Clear();
            string? section = null;
            foreach (var emp in emps)
            {
                var dept = emp.Department?.Name ?? "Ohne Abteilung";
                if (dept != section)
                {
                    section = dept;
                    Rows.Add(new PlanRow(this, null, dept));
                }
                var row = new PlanRow(this, emp, emp.DisplayName);
                row.LoadNote(notes.GetValueOrDefault(emp.Id, ""));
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
        }
        finally { _gate.Release(); }
        RowsRebuilt?.Invoke();
    }

    [RelayCommand] private Task PrevWeekAsync() { Monday = Monday.AddDays(-7); return LoadAsync(); }
    [RelayCommand] private Task NextWeekAsync() { Monday = Monday.AddDays(7); return LoadAsync(); }
    [RelayCommand] private Task TodayAsync() { Monday = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today)); return LoadAsync(); }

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

        Violations.Clear();
        var rowByEmp = Rows.Where(r => !r.IsHeader).ToDictionary(r => r.Employee!.Id);
        foreach (var v in new RosterValidator().Validate(_assignments).OrderBy(v => v.Date))
        {
            if (!rowByEmp.TryGetValue(v.EmployeeId, out var row)) continue;
            var cell = row.Cells[v.Date.DayNumber - Monday.DayNumber];
            cell.Violation = cell.Violation is null ? v.Message : cell.Violation + " " + v.Message;
            Violations.Add($"{row.Title}, {v.Date.ToString("ddd dd.MM.", De)}: {v.Message}");
        }

        OnPropertyChanged(nameof(HasViolations));

        for (var i = 0; i < 7; i++)
        {
            var c = CoverageCalculator.For(Monday.AddDays(i), _assignments, _employees);
            Coverage[i].Early = c.Early;
            Coverage[i].Late = c.Late;
            Coverage[i].Vacation = _assignments.Count(a => a.Date == Monday.AddDays(i) && a.Kind == AssignmentKind.Vacation);
        }
    }
}
