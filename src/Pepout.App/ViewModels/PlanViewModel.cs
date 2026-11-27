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
    private readonly HashSet<string> _collapsed = [];
    private List<ShiftType> _templates = [];
    private List<Employee> _employeeList = [];
    private Dictionary<int, Employee> _employees = [];
    private List<ShiftAssignment> _assignments = [];
    private WeekExtras _extras = WeekExtras.Empty;
    private IReadOnlyList<ShiftAssignment> _before = [];
    private bool _jumping;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title)), NotifyPropertyChangedFor(nameof(WeekLabel)), NotifyPropertyChangedFor(nameof(RangeLabel)), NotifyPropertyChangedFor(nameof(TodayIndex))]
    private DateOnly _monday = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today));

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private int _issueCount;
    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private bool _compact;
    [ObservableProperty] private DateTime _jumpDate = DateTime.Today;

    public BranchConfig Config => branch.Config;
    public ObservableCollection<PlanRow> Rows { get; } = [];
    public ObservableCollection<CheckViewModel> Checks { get; } = [];
    public CoverageCell[] Coverage { get; } = Enumerable.Range(0, 7).Select(_ => new CoverageCell()).ToArray();

    /// <summary>Besetzung je Tag und Halbstunde für die Mini-Balken in der Kopfzeile.</summary>
    public SlotBarInfo[][] DayBars { get; private set; } = [];

    /// <summary>Zeilenstruktur geändert (Woche, Personal, Filter, Abteilungen) – das Raster baut sich neu auf.</summary>
    public event Action? RowsRebuilt;

    /// <summary>Besetzung/Prüfung neu berechnet – nur die Kopfzeile muss aktualisiert werden.</summary>
    public event Action? CoverageChanged;

    /// <summary>Ein Prüfpunkt wurde angeklickt: View soll die Stelle im Raster anzeigen.</summary>
    public event Action<int?, DateOnly?>? FocusRequested;

    public string Title => $"KW {WeekMath.IsoWeek(Monday)}  ·  {Monday:dd.MM.} – {Monday.AddDays(6):dd.MM.yyyy}";
    public string WeekLabel => $"KW {WeekMath.IsoWeek(Monday)}";
    public string RangeLabel => $"{Monday:dd.MM.} – {Monday.AddDays(6):dd.MM.yyyy}";
    public string DayName(int i) => De.DateTimeFormat.GetDayName(Monday.AddDays(i).DayOfWeek);
    public string DayDate(int i) => Monday.AddDays(i).ToString("dd.MM.", De);
    public string DayShort(int i) => $"{DayName(i)[..2]} {Monday.AddDays(i):dd.MM.}";
    public string[] DayHeads => Enumerable.Range(0, 7).Select(i => DayName(i)[..2]).ToArray();

    /// <summary>Spaltenindex des heutigen Tages in dieser Woche, sonst -1.</summary>
    public int TodayIndex
    {
        get
        {
            var d = DateOnly.FromDateTime(DateTime.Today).DayNumber - Monday.DayNumber;
            return d is >= 0 and <= 6 ? d : -1;
        }
    }

    public IReadOnlyDictionary<DateOnly, string> Holidays => HolidayCalendar.For(Monday.Year, Config.State)
        .Concat(Monday.Year != Monday.AddDays(6).Year ? HolidayCalendar.For(Monday.AddDays(6).Year, Config.State) : [])
        .GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.First().Value);

    public Task OnShownAsync() => LoadAsync();

    partial void OnFilterChanged(string value) => RowsRebuilt?.Invoke();
    partial void OnCompactChanged(bool value) => RowsRebuilt?.Invoke();

    partial void OnJumpDateChanged(DateTime value)
    {
        if (_jumping) return;
        var m = WeekMath.MondayOf(DateOnly.FromDateTime(value));
        if (m == Monday) return;
        Monday = m;
        _ = LoadAsync();
    }

    private void SyncJumpDate()
    {
        _jumping = true;
        JumpDate = Monday.ToDateTime(TimeOnly.MinValue);
        _jumping = false;
    }

    public bool IsCollapsed(string section) => _collapsed.Contains(section);

    public void ToggleSection(string section)
    {
        if (!_collapsed.Remove(section)) _collapsed.Add(section);
        RowsRebuilt?.Invoke();
    }

    /// <summary>Klappt die Abteilung einer Person auf, damit ihre Zeile sichtbar ist. True, wenn sich etwas geändert hat.</summary>
    public bool EnsureVisible(int employeeId)
    {
        var row = Rows.FirstOrDefault(r => r.Employee?.Id == employeeId);
        var changed = row is not null && _collapsed.Remove(row.Section);
        if (!string.IsNullOrEmpty(Filter) && row is not null && !row.Title.Contains(Filter, StringComparison.CurrentCultureIgnoreCase))
        {
            Filter = "";
            changed = true;
        }
        if (changed) RowsRebuilt?.Invoke();
        return changed;
    }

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
            _before = data.Before ?? [];

            Rows.Clear();
            string? section = null;
            var sectionIndex = -1;
            foreach (var emp in _employeeList)
            {
                var dept = emp.Department?.Name ?? "Ohne Abteilung";
                if (dept != section)
                {
                    section = dept;
                    sectionIndex++;
                    Rows.Add(new PlanRow(this, null, dept, dept, sectionIndex));
                }
                var row = new PlanRow(this, emp, emp.DisplayName, dept, sectionIndex);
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
            SyncJumpDate();
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(DayHeads));
            OnPropertyChanged(nameof(Config));
            OnPropertyChanged(nameof(Holidays));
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
        foreach (var c in Checks) c.IsExpanded = false;
        if (item is not null) FocusRequested?.Invoke(item.EmployeeId, item.Date);
    }

    /// <summary>Einsatz-Assistent: wer kann diese Lücke füllen?</summary>
    public IReadOnlyList<Candidate> FindReplacements(Gap gap, int? excludeEmployeeId = null) =>
        ReplacementFinder.Find(gap, new WeekContext(Monday, Config, _employeeList, _assignments, _extras, _before), excludeEmployeeId);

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

    private List<(int EmployeeId, DateOnly Date, ShiftEntry Entry)> _lastAuto = [];
    public bool CanUndoAuto => _lastAuto.Count > 0;

    /// <summary>
    /// Füllt leere Felder automatisch: Standardwoche (A/B nach Kalenderwoche), danach Lücken in Besetzung, Kasse, Abschluss und eigenen Regeln.
    /// Beachtet Wünsche, Personenregeln und Arbeitszeitrecht; vorhandene Einträge bleiben unverändert.
    /// </summary>
    [RelayCommand]
    private async Task AutoFillAsync()
    {
        var variant = WeekMath.IsoWeek(Monday) % 2 == 1 ? "A" : "B";
        AutoPlanResult result;
        await _gate.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var ids = _employeeList.Select(e => e.Id).ToList();
            var standard = (await db.StandardWeek.AsNoTracking().Where(s => s.Variant == variant && ids.Contains(s.EmployeeId)).ToListAsync())
                .Where(s => s.Kind != AssignmentKind.Unplanned).Select(s => (s.EmployeeId, s.Day, s.ToEntry())).ToList();
            result = AutoPlanner.Fill(new WeekContext(Monday, Config, _employeeList, _assignments, _extras, _before), standard);

            foreach (var c in result.Changes)
            {
                var a = new ShiftAssignment { EmployeeId = c.EmployeeId, Date = c.Date };
                a.Apply(c.Entry);
                db.Assignments.Add(a);
            }
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            Message = "Automatik fehlgeschlagen: " + ex.Message;
            return;
        }
        finally { _gate.Release(); }

        _lastAuto = [.. result.Changes.Select(c => (c.EmployeeId, c.Date, c.Entry))];
        OnPropertyChanged(nameof(CanUndoAuto));
        Message = result.Changes.Count == 0
            ? "Automatik: nichts einzutragen" + (result.Open.Count > 0 ? $", {result.Open.Count} Lücken bleiben offen." : " – alles ist belegt.")
            : $"Automatisch gefüllt: {result.FromStandard} aus Standardwoche {variant}, {result.FromGaps} Lücken geschlossen"
              + (result.Skipped.Count > 0 ? $", {result.Skipped.Count} wegen Wünschen/Regeln übersprungen" : "")
              + (result.Open.Count > 0 ? $", {result.Open.Count} Lücken offen." : ".");
        await LoadAsync();

        if (result.Skipped.Count + result.Open.Count > 0)
        {
            var lines = new List<string>();
            if (result.Skipped.Count > 0) lines.Add("Nicht übernommen (Wünsche/Regeln):\n  " + string.Join("\n  ", result.Skipped.Take(12)) + (result.Skipped.Count > 12 ? "\n  …" : ""));
            if (result.Open.Count > 0) lines.Add("Weiter offen (niemand passend gefunden):\n  " + string.Join("\n  ", result.Open.Take(12)) + (result.Open.Count > 12 ? "\n  …" : ""));
            System.Windows.MessageBox.Show(string.Join("\n\n", lines) + "\n\nMit „Automatik rückgängig“ nimmst du alle automatischen Einträge wieder heraus.",
                "Automatisch füllen", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        }
    }

    /// <summary>Nimmt die Einträge der letzten Automatik wieder heraus (nur solange sie unverändert sind).</summary>
    [RelayCommand]
    private async Task UndoAutoFillAsync()
    {
        if (_lastAuto.Count == 0) return;
        var removed = 0;
        await _gate.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            foreach (var (emp, date, entry) in _lastAuto)
            {
                var a = await db.Assignments.FirstOrDefaultAsync(x => x.EmployeeId == emp && x.Date == date);
                if (a is null || a.Kind != entry.Kind || a.Start != entry.Start || a.End != entry.End) continue;
                db.Assignments.Remove(a);
                removed++;
            }
            await db.SaveChangesAsync();
        }
        finally { _gate.Release(); }
        _lastAuto = [];
        OnPropertyChanged(nameof(CanUndoAuto));
        Message = $"Automatik rückgängig: {removed} Einträge entfernt";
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
        var warn = Math.Max(0.5, cfg.WeekDiffWarn);

        foreach (var row in Rows.Where(r => !r.IsHeader))
        {
            var soll = row.Employee!.WeeklyHours;
            var hours = WeekHours.Calculate(byEmployee[row.Employee.Id].Select(a => a.ToEntry()), soll);
            row.WeekHoursText = hours == 0 ? "" : hours.ToString("0.00", De);
            row.SumText = hours == 0 && soll == 0 ? "" : soll > 0 ? $"{hours.ToString("0.0", De)} / {soll:0.#}" : hours.ToString("0.0", De);
            row.HoursValue = hours;
            row.SollValue = soll;
            var delta = hours - soll;
            row.DeltaText = soll <= 0 ? "" : (delta > 0 ? "+" : "") + delta.ToString("0.0", De);
            row.HoursBrush = soll <= 0 ? Palette.Ok : Math.Abs(delta) <= warn ? Palette.Ok : Math.Abs(delta) <= warn * 2.5 ? Palette.Warn : Palette.Error;
            foreach (var c in row.Cells) c.Violation = null;
        }

        // Abteilungs-Kopfzeilen: Personen und Stunden
        foreach (var header in Rows.Where(r => r.IsHeader))
        {
            var members = Rows.Where(r => !r.IsHeader && r.Section == header.Title).ToList();
            var ist = members.Sum(m => m.HoursValue);
            var soll = members.Sum(m => m.SollValue);
            header.Summary = soll > 0
                ? $"{members.Count} {(members.Count == 1 ? "Person" : "Personen")} · {ist.ToString("0", De)} / {soll:0} Std"
                : $"{members.Count} {(members.Count == 1 ? "Person" : "Personen")}";
        }

        // Wochen-Check
        var results = WeekChecker.Run(new WeekContext(Monday, cfg, _employeeList, _assignments, _extras, _before));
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

        // Besetzung je Halbstunde als Mini-Balken je Tag
        var slots = SlotCoverage.Slots(cfg);
        var counts = SlotCoverage.Count(Monday, _assignments, _employees, cfg);
        var bars = new SlotBarInfo[7][];
        for (var d = 0; d < 7; d++)
        {
            var min = cfg.MinStaff[d];
            var peak = Math.Max(1, Math.Max(counts[d].DefaultIfEmpty(0).Max(), min));
            bars[d] = [.. Enumerable.Range(0, slots.Count).Select(i => new SlotBarInfo(
                counts[d][i] == 0 ? 2 : Math.Max(3, 26.0 * counts[d][i] / peak),
                min <= 0 ? Palette.Mid : counts[d][i] < min ? Palette.Error : Palette.Ok,
                $"{slots[i]:HH\\:mm}: {counts[d][i]} anwesend" + (min > 0 ? $" (Minimum {min})" : "")))];
        }
        DayBars = bars;

        for (var i = 0; i < 7; i++)
        {
            var c = CoverageCalculator.For(Monday.AddDays(i), _assignments, _employees, cfg);
            Coverage[i].Early = c.Early;
            Coverage[i].Mid = c.Mid;
            Coverage[i].Late = c.Late;
            Coverage[i].Vacation = _assignments.Count(a => a.Date == Monday.AddDays(i) && a.Kind == AssignmentKind.Vacation);
        }
        CoverageChanged?.Invoke();
    }
}
