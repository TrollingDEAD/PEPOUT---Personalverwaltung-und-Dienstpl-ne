using Pepout.App.Services;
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
    : ObservableObject, IPage, IPeriodNavigation, IUndoable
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

            await LoadPublicationAsync();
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
    void IPeriodNavigation.Earlier() => _ = PrevWeekAsync();
    void IPeriodNavigation.Later() => _ = NextWeekAsync();
    void IPeriodNavigation.Today() => _ = TodayAsync();

    [RelayCommand]
    private void GoTo(CheckItem? item)
    {
        foreach (var c in Checks) c.IsExpanded = false;
        if (item is not null) FocusRequested?.Invoke(item.EmployeeId, item.Date);
    }

    // Sprung aus dem Cockpit: Woche laden, dann Stelle anzeigen bzw. Einspringer suchen, sobald die Seite sichtbar ist.
    public (int? EmployeeId, DateOnly? Date)? PendingFocus { get; private set; }
    public Gap? PendingGap { get; private set; }
    public event Action? PendingRequested;

    public async Task JumpToAsync(DateOnly monday, int? employeeId, DateOnly? date, Gap? gap = null)
    {
        Monday = WeekMath.MondayOf(monday);
        await LoadAsync();
        PendingFocus = gap is null && (employeeId is not null || date is not null) ? (employeeId, date) : null;
        PendingGap = gap;
        PendingRequested?.Invoke();
    }

    public void ClearPending() { PendingFocus = null; PendingGap = null; }

    /// <summary>Wochenbericht für die aktuelle Woche.</summary>
    public WeekReport BuildReport()
    {
        var changes = new List<string>();
        if (_publication is not null)
            foreach (var row in Rows.Where(r => !r.IsHeader))
                foreach (var cell in row.Cells.Where(c => c.ChangedSincePublish))
                    changes.Add($"{row.Title}, {DayShort(cell.Date.DayNumber - Monday.DayNumber)}: {ShiftParser.Format(_published.GetValueOrDefault((row.Employee!.Id, cell.Date), ShiftEntry.Unplanned)) switch { "" => "leer", var o => o }} → {(cell.Text is { Length: > 0 } t ? t : "leer")}");
        return WeekReport.Build(new WeekContext(Monday, Config, _employeeList, _assignments, _extras, _before), branch.Current.Name, changes, _publication is null ? null : PublicationText);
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

    /// <summary>Namen aller Wochenvorlagen (A, B und selbst angelegte).</summary>
    public async Task<List<string>> StandardVariantsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var ids = _employeeList.Select(e => e.Id).ToList();
        var names = await db.StandardWeek.AsNoTracking().Where(s => ids.Contains(s.EmployeeId)).Select(s => s.Variant).Distinct().ToListAsync();
        return ["A", "B", .. names.Where(n => n is not ("A" or "B")).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)];
    }

    // ------------------------------------------------------------------ Veröffentlichen (Aushang-Stand)

    private PlanPublication? _publication;
    private Dictionary<(int, DateOnly), ShiftEntry> _published = [];

    [ObservableProperty] private string _publicationText = "Noch nicht veröffentlicht";
    [ObservableProperty] private int _changesSincePublish;
    public bool HasPublication => _publication is not null;

    private async Task LoadPublicationAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        _publication = await db.Publications.AsNoTracking().Where(p => p.BranchId == branch.Id && p.WeekStart == Monday).OrderByDescending(p => p.Version).FirstOrDefaultAsync();
        _published = _publication is null ? [] : _publication.Snapshot.ToDictionary(s => (s.EmployeeId, s.Date), s => s.ToEntry());
        OnPropertyChanged(nameof(HasPublication));
    }

    /// <summary>Markiert Felder, die sich seit dem Aushang geändert haben, und aktualisiert die Zusammenfassung.</summary>
    private void UpdatePublicationMarks()
    {
        var changes = 0;
        foreach (var row in Rows.Where(r => !r.IsHeader))
            foreach (var cell in row.Cells)
            {
                var was = _published.GetValueOrDefault((row.Employee!.Id, cell.Date), ShiftEntry.Unplanned);
                var changed = _publication is not null && was != cell.Entry;
                cell.ChangedSincePublish = changed;
                if (changed) changes++;
            }
        ChangesSincePublish = changes;
        PublicationText = _publication is null ? "Noch nicht veröffentlicht"
            : $"Stand {_publication.Version} · {_publication.PublishedAt:dd.MM. HH:mm}" + (changes == 0 ? " · unverändert" : $" · {changes} Änderung{(changes == 1 ? "" : "en")} seit dem Aushang");
    }

    /// <summary>Hält den aktuellen Stand der Woche als neue Version fest, z. B. beim Aushängen oder Weitergeben.</summary>
    [RelayCommand]
    private async Task PublishAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        var note = Dialogs.AskText("Plan veröffentlichen", $"Stand von {Title} festhalten. Bemerkung (optional):", "", "z. B. Aushang Filiale, an Team verschickt");
        if (note is null) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var version = (await db.Publications.Where(p => p.BranchId == branch.Id && p.WeekStart == Monday).MaxAsync(p => (int?)p.Version) ?? 0) + 1;
            var pub = new PlanPublication
            {
                BranchId = branch.Id, WeekStart = Monday, Version = version, PublishedAt = DateTime.Now, PublishedBy = CurrentUser.Name, Note = note.Trim(),
                Snapshot = [.. _assignments.Select(a => new PlanSnapshotEntry(a.EmployeeId, a.Date, a.Kind, a.Start, a.End, a.BreakMinutes))],
            };
            db.Publications.Add(pub);
            await db.SaveChangesAsync();
        }
        await LoadPublicationAsync();
        UpdatePublicationMarks();
        Message = $"Stand {_publication!.Version} veröffentlicht – spätere Änderungen werden im Plan markiert.";
    }

    public event Action<IReadOnlyList<PlanPublication>>? PublicationsRequested;

    [RelayCommand]
    private async Task ShowPublicationsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var list = await db.Publications.AsNoTracking().Where(p => p.BranchId == branch.Id && p.WeekStart == Monday).OrderByDescending(p => p.Version).ToListAsync();
        PublicationsRequested?.Invoke(list);
    }

    /// <summary>Stellt die Woche auf einen veröffentlichten Stand zurück. Ein Rückgängig stellt den jetzigen Stand wieder her.</summary>
    /// <summary>Anzahl der Felder, in denen ein veröffentlichter Stand vom jetzigen Plan abweicht.</summary>
    public int DiffToCurrent(PlanPublication pub)
    {
        var target = pub.Snapshot.ToDictionary(s => (s.EmployeeId, s.Date), s => s.ToEntry());
        var current = _assignments.ToDictionary(a => (a.EmployeeId, a.Date), a => a.ToEntry());
        return target.Keys.Union(current.Keys).Count(k => target.GetValueOrDefault(k, ShiftEntry.Unplanned) != current.GetValueOrDefault(k, ShiftEntry.Unplanned));
    }

    public async Task RestorePublicationAsync(PlanPublication pub)
    {
        var target = pub.Snapshot.ToDictionary(s => (s.EmployeeId, s.Date), s => s.ToEntry());
        var current = _assignments.ToDictionary(a => (a.EmployeeId, a.Date), a => a.ToEntry());
        var keys = target.Keys.Union(current.Keys);
        var changes = keys.Select(k => new PlanChange(k.Item1, k.Item2, current.GetValueOrDefault(k, ShiftEntry.Unplanned), target.GetValueOrDefault(k, ShiftEntry.Unplanned)))
            .Where(c => c.Before != c.After).ToList();
        if (changes.Count == 0) { Message = "Die Woche entspricht schon diesem Stand."; return; }
        await ApplyChangesAsync(changes, useBefore: false);
        PushUndo(changes);
        await LoadAsync();
        Message = $"Stand {pub.Version} wiederhergestellt ({changes.Count} Einträge angepasst).";
    }

    // ------------------------------------------------------------------ Rückgängig / Wiederholen

    private record PlanChange(int EmployeeId, DateOnly Date, ShiftEntry Before, ShiftEntry After);

    private readonly Stack<List<PlanChange>> _undo = new();
    private readonly Stack<List<PlanChange>> _redo = new();
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    private void PushUndo(List<PlanChange> changes)
    {
        changes = [.. changes.Where(c => c.Before != c.After)];
        if (changes.Count == 0) return;
        _undo.Push(changes);
        if (_undo.Count > 100) { var keep = _undo.Reverse().Skip(_undo.Count - 100).ToArray(); _undo.Clear(); foreach (var k in keep) _undo.Push(k); }
        _redo.Clear();
        NotifyUndoState();
    }

    private void NotifyUndoState()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    /// <summary>Schreibt die Einträge der Änderungsgruppe (vorher oder nachher) in die Datenbank.</summary>
    private async Task ApplyChangesAsync(IEnumerable<PlanChange> changes, bool useBefore)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        await _gate.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            foreach (var c in changes)
            {
                var entry = useBefore ? c.Before : c.After;
                var existing = await db.Assignments.FirstOrDefaultAsync(a => a.EmployeeId == c.EmployeeId && a.Date == c.Date);
                if (entry.Kind == AssignmentKind.Unplanned) { if (existing is not null) db.Assignments.Remove(existing); }
                else
                {
                    if (existing is null) db.Assignments.Add(existing = new ShiftAssignment { EmployeeId = c.EmployeeId, Date = c.Date });
                    existing.Apply(entry);
                }
            }
            await db.SaveChangesAsync();
        }
        finally { _gate.Release(); }
    }

    [RelayCommand]
    public async Task UndoAsync()
    {
        if (_undo.Count == 0) return;
        var group = _undo.Pop();
        await ApplyChangesAsync(group, useBefore: true);
        _redo.Push(group);
        NotifyUndoState();
        await ShowAsync(group, $"Rückgängig: {group.Count} {(group.Count == 1 ? "Änderung" : "Änderungen")}");
    }

    [RelayCommand]
    public async Task RedoAsync()
    {
        if (_redo.Count == 0) return;
        var group = _redo.Pop();
        await ApplyChangesAsync(group, useBefore: false);
        _undo.Push(group);
        NotifyUndoState();
        await ShowAsync(group, $"Wiederholt: {group.Count} {(group.Count == 1 ? "Änderung" : "Änderungen")}");
    }

    private async Task ShowAsync(List<PlanChange> group, string message)
    {
        var week = WeekMath.MondayOf(group.OrderBy(c => c.Date).First().Date);
        Monday = week;
        await LoadAsync();
        Message = message;
    }

    /// <summary>Mögliche Tauschpartner für den Dienst einer Person an einem Tag, mit Regelprüfung.</summary>
    public IReadOnlyList<SwapOption> SwapOptions(DayCell cell) =>
        ShiftSwapper.Options(new WeekContext(Monday, Config, _employeeList, _assignments, _extras, _before), cell.Row.Employee!.Id, cell.Date);

    /// <summary>Tauscht den Dienst der Zelle mit der gewählten Person am selben Tag.</summary>
    public async Task SwapAsync(DayCell cell, SwapOption option)
    {
        var me = cell.Row.Employee!.Id;
        var date = cell.Date;
        var mine = cell.Entry;
        var theirs = option.OtherEntry;
        var changes = new List<PlanChange>
        {
            new(me, date, mine, theirs),
            new(option.Other.Id, date, theirs, mine),
        };
        await ApplyChangesAsync(changes, useBefore: false);
        PushUndo(changes);
        await LoadAsync();
        Message = $"Dienst getauscht: {cell.Row.Title} ↔ {option.Other.DisplayName} am {date:dd.MM.}";
    }

    /// <summary>Kopiert den Eintrag einer Zelle in die folgenden Tage (bis einschließlich <paramref name="lastDay"/>, 0 = Montag).</summary>
    public async Task FillRightAsync(DayCell cell, int lastDay)
    {
        var from = cell.Date.DayNumber - Monday.DayNumber;
        var entry = cell.Entry;
        var changes = new List<PlanChange>();
        for (var d = from + 1; d <= lastDay && d <= 6; d++)
        {
            var date = Monday.AddDays(d);
            var before = _assignments.FirstOrDefault(a => a.EmployeeId == cell.Row.Employee!.Id && a.Date == date)?.ToEntry() ?? ShiftEntry.Unplanned;
            changes.Add(new PlanChange(cell.Row.Employee!.Id, date, before, entry));
        }
        changes = [.. changes.Where(c => c.Before != c.After)];
        if (changes.Count == 0) { Message = "Nichts zu übertragen"; return; }
        await ApplyChangesAsync(changes, useBefore: false);
        PushUndo(changes);
        await LoadAsync();
        Message = $"{changes.Count} Tage ausgefüllt mit {ShiftParser.Format(entry)}";
    }

    /// <summary>Leert die Zeile einer Person von diesem Tag bis Sonntag oder nur das Wochenende.</summary>
    public async Task ClearRangeAsync(PlanRow row, int firstDay, int lastDay)
    {
        var changes = new List<PlanChange>();
        for (var d = firstDay; d <= lastDay; d++)
        {
            var date = Monday.AddDays(d);
            var before = _assignments.FirstOrDefault(a => a.EmployeeId == row.Employee!.Id && a.Date == date)?.ToEntry() ?? ShiftEntry.Unplanned;
            changes.Add(new PlanChange(row.Employee!.Id, date, before, ShiftEntry.Unplanned));
        }
        changes = [.. changes.Where(c => c.Before != c.After)];
        if (changes.Count == 0) return;
        await ApplyChangesAsync(changes, useBefore: false);
        PushUndo(changes);
        await LoadAsync();
        Message = $"{changes.Count} Einträge geleert";
    }

    /// <summary>Füllt leere Felder dieser Woche mit der Standardwoche (A, B oder automatisch nach Kalenderwoche).</summary>
    public async Task ApplyStandardWeekAsync(string? variant)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        variant ??= WeekMath.IsoWeek(Monday) % 2 == 1 ? "A" : "B";
        int added = 0;
        var undoGroup = new List<PlanChange>();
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
                undoGroup.Add(new PlanChange(s.EmployeeId, date, ShiftEntry.Unplanned, s.ToEntry()));
            }
            await db.SaveChangesAsync();
        }
        finally { _gate.Release(); }
        PushUndo(undoGroup);
        Message = added == 0
            ? $"Standardwoche {variant}: nichts einzutragen (leer oder alles schon geplant)"
            : $"Standardwoche {variant}: {added} Einträge übernommen";
        await LoadAsync();
    }

    /// <summary>Planungsvorschläge sind berechnet: die Ansicht zeigt sie zum Vergleichen und Übernehmen.</summary>
    public event Action<IReadOnlyList<AutoPlanVariant>, IReadOnlyDictionary<int, string>, string>? AutoPlanProposed;

    /// <summary>
    /// Berechnet drei Planungsvarianten für leere Felder: Standardwoche (A/B nach Kalenderwoche), danach Lücken in Besetzung, Kasse, Abschluss und eigenen Regeln.
    /// Beachtet Wünsche, Personenregeln und Arbeitszeitrecht; vorhandene Einträge bleiben unverändert.
    /// </summary>
    public async Task<(IReadOnlyList<AutoPlanVariant> Variants, string Variant)> ComputeAutoPlanAsync()
    {
        var variant = WeekMath.IsoWeek(Monday) % 2 == 1 ? "A" : "B";
        List<(int EmployeeId, int Day, ShiftEntry Entry)> standard;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var ids = _employeeList.Select(e => e.Id).ToList();
            standard = (await db.StandardWeek.AsNoTracking().Where(s => s.Variant == variant && ids.Contains(s.EmployeeId)).ToListAsync())
                .Where(s => s.Kind != AssignmentKind.Unplanned).Select(s => (s.EmployeeId, s.Day, s.ToEntry())).ToList();
        }
        var ctx = new WeekContext(Monday, Config, [.. _employeeList], [.. _assignments], _extras, [.. _before]);
        var variants = await Task.Run(() => AutoPlanner.Variants(ctx, standard));
        return (variants, variant);
    }

    [RelayCommand]
    private async Task AutoFillAsync()
    {
        try
        {
            var (variants, variant) = await ComputeAutoPlanAsync();
            if (variants.All(v => v.Result.Changes.Count == 0))
            {
                var open = variants.Max(v => v.Result.Open.Count);
                Message = "Automatik: nichts einzutragen" + (open > 0 ? $", {open} Lücken bleiben offen." : " – alles ist belegt.");
                return;
            }
            AutoPlanProposed?.Invoke(variants, _employeeList.ToDictionary(e => e.Id, e => e.DisplayName), variant);
        }
        catch (Exception ex) { Message = "Automatik fehlgeschlagen: " + ex.Message; }
    }

    /// <summary>Trägt die Einträge einer gewählten Variante ein. Ein Rückgängig nimmt alle wieder heraus.</summary>
    public async Task ApplyAutoPlanAsync(AutoPlanVariant variant, string standardVariant)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        var result = variant.Result;
        await _gate.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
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

        PushUndo([.. result.Changes.Select(c => new PlanChange(c.EmployeeId, c.Date, ShiftEntry.Unplanned, c.Entry))]);
        Message = $"„{variant.Name}“ übernommen: {result.FromStandard} aus Standardwoche {standardVariant}, {result.FromGaps} Lücken geschlossen"
                  + (result.Skipped.Count > 0 ? $", {result.Skipped.Count} wegen Wünschen/Regeln übersprungen" : "")
                  + (result.Open.Count > 0 ? $", {result.Open.Count} Lücken offen." : ".");
        await LoadAsync();
    }
    /// <summary>Übernimmt die Vorwoche in alle noch leeren Felder dieser Woche.</summary>
    [RelayCommand]
    private async Task CopyPreviousWeekAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        await _gate.WaitAsync();
        int copied = 0;
        var undoGroup = new List<PlanChange>();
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
                undoGroup.Add(new PlanChange(p.EmployeeId, date, ShiftEntry.Unplanned, p.ToEntry()));
            }
            await db.SaveChangesAsync();
        }
        finally { _gate.Release(); }
        PushUndo(undoGroup);
        Message = $"{copied} Einträge aus der Vorwoche übernommen";
        await LoadAsync();
    }

    public void TryEdit(DayCell cell, string value)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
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
            var wasWork = existing?.IsWork == true;
            PushUndo([new PlanChange(empId, cell.Date, existing?.ToEntry() ?? ShiftEntry.Unplanned, entry)]);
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
            // Krankmeldung für einen geplanten Dienst: entsteht eine Lücke, gleich Einspringer anbieten
            if (entry.Kind == AssignmentKind.Sick && wasWork) SuggestCover(cell.Row.Title, cell.Date);
        }
        catch (Exception ex)
        {
            Message = "Speichern fehlgeschlagen: " + ex.Message;
        }
        finally { _gate.Release(); }
    }

    public async void NoteChanged(PlanRow row)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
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

    private IReadOnlyList<CheckResult> _lastResults = [];

    /// <summary>Eine Krankmeldung hat eine Besetzungslücke aufgerissen: Person, Datum und die Lücke.</summary>
    public event Action<string, Gap>? CoverSuggested;

    private void SuggestCover(string name, DateOnly date)
    {
        var gap = _lastResults.Where(r => r.Key == "staffing").SelectMany(r => r.Items).FirstOrDefault(i => i.Gap?.Date == date)?.Gap;
        if (gap is not null) CoverSuggested?.Invoke(name, gap);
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

        UpdatePublicationMarks();

        // Wochen-Check
        var results = WeekChecker.Run(new WeekContext(Monday, cfg, _employeeList, _assignments, _extras, _before));
        _lastResults = results;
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
            var prof = cfg.ProfileFor(Monday.AddDays(d));
            var min = prof.Closed ? 0 : prof.MinStaff;
            var peak = Math.Max(1, Math.Max(counts[d].DefaultIfEmpty(0).Max(), min));
            bars[d] = [.. Enumerable.Range(0, slots.Count).Select(i => new SlotBarInfo(
                counts[d][i] == 0 ? 2 : Math.Max(3, 26.0 * counts[d][i] / peak),
                min <= 0 || !prof.Contains(slots[i]) ? Palette.Mid : counts[d][i] < min ? Palette.Error : Palette.Ok,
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
