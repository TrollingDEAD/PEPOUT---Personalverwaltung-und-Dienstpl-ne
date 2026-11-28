using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.App.Services;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

/// <summary>Eine Seite der Hauptnavigation; wird beim Anzeigen aktualisiert.</summary>
public interface IPage
{
    Task OnShownAsync();
}

/// <summary>Seite mit Zeitraum, durch den sich per Tastatur blättern lässt (Alt+Pfeil links/rechts, Strg+Pos1).</summary>
public interface IPeriodNavigation
{
    void Earlier();
    void Later();
    void Today();
}

/// <summary>Seite mit Rückgängig/Wiederholen (Strg+Z / Strg+Y).</summary>
public interface IUndoable
{
    bool CanUndo { get; }
    bool CanRedo { get; }
    Task UndoAsync();
    Task RedoAsync();
}

/// <summary>Eine Person in der Liste.</summary>
public class PersonItem(Employee employee, string section, int sectionIndex)
{
    public Employee Employee { get; } = employee;
    public int Id => Employee.Id;
    public string Name => string.IsNullOrWhiteSpace(Employee.LastName) && string.IsNullOrWhiteSpace(Employee.FirstName) ? "(ohne Namen)" : Employee.DisplayName;
    public string Initial => string.IsNullOrWhiteSpace(Employee.LastName) ? "?" : Employee.LastName.Trim()[..1].ToUpperInvariant();
    public string Section { get; } = section;
    public int SectionIndex { get; } = sectionIndex;
    public int SortOrder => Employee.SortOrder;
    public Brush DeptBrush => Palette.DeptBrush(SectionIndex);
    public bool IsActive => Employee.IsActive;
    public double Opacity => Employee.IsActive ? 1 : 0.5;
    public string Sub => (Employee.WeeklyHours > 0 ? $"Soll {Employee.WeeklyHours:0.#} Std" : "auf Abruf") + $" · {Employee.VacationDays} Urlaubstage";
    public IReadOnlyList<string> Chips
    {
        get
        {
            var chips = new List<string>();
            if (Employee.IsTrainee) chips.Add("Azubi");
            else if (!string.IsNullOrWhiteSpace(Employee.Role)) chips.Add(Employee.Role);
            if (Employee.WeeklyHours <= 0) chips.Add("Aushilfe");
            if (!Employee.IsActive) chips.Add("ehemalig");
            return chips;
        }
    }
}

/// <summary>Bearbeitbare Kopie einer Person; gespeichert wird erst auf Wunsch.</summary>
public partial class PersonEditor : ObservableObject
{
    public int Id { get; set; }
    public bool IsNew => Id == 0;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] private string _salutation = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] private string _firstName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] private string _lastName = "";

    public string Title
    {
        get
        {
            var name = string.Join(" ", new[] { Salutation, FirstName, LastName }.Where(s => !string.IsNullOrWhiteSpace(s)));
            return name.Length == 0 ? "Neue Person" : name;
        }
    }
    [ObservableProperty] private string _personnelNumber = "";
    [ObservableProperty] private int? _departmentId;
    [ObservableProperty] private bool _isTrainee;
    [ObservableProperty] private string _role = "";
    [ObservableProperty] private string _weeklyHours = "40";
    [ObservableProperty] private string _vacationDays = "30";
    [ObservableProperty] private string _carryHours = "0";
    [ObservableProperty] private bool _isActive = true;
    [ObservableProperty] private string _hourlyRate = "0";
    [ObservableProperty] private string _earningsLimit = "0";
    [ObservableProperty] private DateTime? _probationEnd;
    [ObservableProperty] private DateTime? _contractEnd;
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _isDirty;

    public static IReadOnlyList<string> Salutations { get; } = ["", "Frau", "Herr"];

    public static PersonEditor From(Employee e) => new()
    {
        Id = e.Id, Salutation = e.Salutation, FirstName = e.FirstName, LastName = e.LastName, PersonnelNumber = e.PersonnelNumber,
        DepartmentId = e.DepartmentId, IsTrainee = e.IsTrainee, Role = e.Role,
        WeeklyHours = e.WeeklyHours.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")),
        VacationDays = e.VacationDays.ToString(), CarryHours = e.CarryHours.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")),
        IsActive = e.IsActive,
        HourlyRate = e.HourlyRate.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")),
        EarningsLimit = e.MonthlyEarningsLimit.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")),
        ProbationEnd = e.ProbationEnd?.ToDateTime(TimeOnly.MinValue),
        ContractEnd = e.ContractEnd?.ToDateTime(TimeOnly.MinValue),
    };
}

public partial class ContractItem : ObservableObject
{
    [ObservableProperty] private DateTime _validFrom = DateTime.Today;
    [ObservableProperty] private double _weeklyHours = 40;
    [ObservableProperty] private double _vacationDays = 30;
    [ObservableProperty] private double _hourlyRate;
    [ObservableProperty] private string _note = "";
}

public partial class SkillToggle(SkillToggleHost host, int skillId, string name, bool on) : ObservableObject
{
    public int SkillId { get; } = skillId;
    public string Name { get; } = name;

    [ObservableProperty] private bool _isOn = on;

    partial void OnIsOnChanged(bool value) => host(this, value);
}

public delegate void SkillToggleHost(SkillToggle toggle, bool value);

public partial class DeptItem : ObservableObject
{
    public int Id { get; set; }
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private bool _countsAsSales = true;
    public int SortOrder { get; set; }
    public int Members { get; set; }
    public int Index { get; set; }
    public Brush Color => Palette.DeptBrush(Index);
    public string MembersText => $"{Members} {(Members == 1 ? "Person" : "Personen")}";
}

public partial class EmployeesViewModel(IDbContextFactory<PepoutDbContext> dbFactory, WeekRepository weeks, BranchContext branch, ImportWorkflow import)
    : ObservableObject, IPage
{
    private static readonly CultureInfo De = new("de-DE");
    private readonly ObservableCollection<PersonItem> _items = [];
    private bool _loadingEditor;
    private ICollectionView? _view;

    [ObservableProperty] private int _tab;                // 0 Personal, 1 Abteilungen
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _showFormer;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _count = "";

    [ObservableProperty] private PersonItem? _selected;
    [ObservableProperty] private PersonEditor? _editor;

    // Jahresübersicht der gewählten Person
    [ObservableProperty] private string _statVacation = "";
    [ObservableProperty] private double _statVacationValue;
    [ObservableProperty] private double _statVacationMax = 1;
    [ObservableProperty] private string _statSick = "";
    [ObservableProperty] private string _statBalance = "";
    [ObservableProperty] private Brush _statBalanceBrush = Palette.Ok;

    public ObservableCollection<Department> Departments { get; } = [];
    public ObservableCollection<SkillToggle> Skills { get; } = [];
    public ObservableCollection<DeptItem> DeptItems { get; } = [];
    [ObservableProperty] private string _newDeptName = "";

    /// <summary>Gruppierte, gefilterte Sicht für die Liste.</summary>
    public ICollectionView View => _view ??= CreateView();

    public event Action<string>? ShowInPlanRequested;

    public Task OnShownAsync() => LoadAsync();

    private ICollectionView CreateView()
    {
        var v = CollectionViewSource.GetDefaultView(_items);
        v.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PersonItem.Section)));
        v.SortDescriptions.Add(new SortDescription(nameof(PersonItem.SectionIndex), ListSortDirection.Ascending));
        v.SortDescriptions.Add(new SortDescription(nameof(PersonItem.SortOrder), ListSortDirection.Ascending));
        v.Filter = o => o is PersonItem p && (ShowFormer || p.IsActive) &&
            (Search.Length == 0 || p.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase) || p.Section.Contains(Search, StringComparison.CurrentCultureIgnoreCase));
        return v;
    }

    partial void OnSearchChanged(string value) { View.Refresh(); UpdateCount(); }
    partial void OnShowFormerChanged(bool value) { View.Refresh(); UpdateCount(); }

    private void UpdateCount()
    {
        var shown = _items.Count(p => (ShowFormer || p.IsActive) && (Search.Length == 0 ||
            p.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase) || p.Section.Contains(Search, StringComparison.CurrentCultureIgnoreCase)));
        Count = Search.Length == 0 ? $"{shown} {(shown == 1 ? "Person" : "Personen")}" : $"{shown} von {_items.Count(p => ShowFormer || p.IsActive)}";
    }

    // ------------------------------------------------------------------ Laden

    [RelayCommand]
    public async Task LoadAsync()
    {
        var keep = Selected?.Id;
        await using var db = await dbFactory.CreateDbContextAsync();
        var depts = await db.Departments.AsNoTracking().Where(d => d.BranchId == branch.Id).OrderBy(d => d.SortOrder).ThenBy(d => d.Name).ToListAsync();
        Departments.Clear();
        foreach (var d in depts) Departments.Add(d);

        var employees = await db.Employees.AsNoTracking().Where(e => e.BranchId == branch.Id).ToListAsync();
        _items.Clear();
        foreach (var e in employees)
        {
            var d = depts.FirstOrDefault(x => x.Id == e.DepartmentId);
            var idx = d is null ? depts.Count : depts.IndexOf(d);
            _items.Add(new PersonItem(e, d?.Name ?? "Ohne Abteilung", idx));
        }

        DeptItems.Clear();
        for (var i = 0; i < depts.Count; i++)
            DeptItems.Add(new DeptItem
            {
                Id = depts[i].Id, Name = depts[i].Name, CountsAsSales = depts[i].CountsAsSales, SortOrder = depts[i].SortOrder, Index = i,
                Members = employees.Count(e => e.DepartmentId == depts[i].Id),
            });

        View.Refresh();
        UpdateCount();
        Selected = _items.FirstOrDefault(p => p.Id == keep) ?? View.Cast<PersonItem>().FirstOrDefault();
        if (Selected is null) { Editor = null; Skills.Clear(); }
    }

    partial void OnSelectedChanged(PersonItem? value)
    {
        if (value is null) return;
        _ = LoadEditorAsync(value.Employee);
    }

    public ObservableCollection<ContractItem> Contracts { get; } = [];

    [RelayCommand]
    private void AddContract()
    {
        var c = new ContractItem { ValidFrom = DateTime.Today };
        if (Editor is { } ed)
        {
            if (TryNumber(ed.WeeklyHours, out var soll)) c.WeeklyHours = soll;
            if (double.TryParse(ed.VacationDays, out var vac)) c.VacationDays = vac;
            if (TryNumber(ed.HourlyRate, out var rate)) c.HourlyRate = rate;
        }
        Contracts.Add(c);
        if (Editor is not null) Editor.IsDirty = true;
    }

    [RelayCommand]
    private void RemoveContract(ContractItem? item)
    {
        if (item is null) return;
        Contracts.Remove(item);
        if (Editor is not null) Editor.IsDirty = true;
    }

    private async Task LoadEditorAsync(Employee e)
    {
        await using (var cdb = await dbFactory.CreateDbContextAsync())
        {
            Contracts.Clear();
            foreach (var c in await cdb.Contracts.AsNoTracking().Where(c => c.EmployeeId == e.Id).OrderBy(c => c.ValidFrom).ToListAsync())
                Contracts.Add(new ContractItem { ValidFrom = c.ValidFrom.ToDateTime(TimeOnly.MinValue), WeeklyHours = c.WeeklyHours, VacationDays = c.VacationDays, HourlyRate = c.HourlyRate, Note = c.Note });
        }
        BeginEdit(PersonEditor.From(e));
        Message = "";
        await LoadStatsAndSkillsAsync(e);
    }

    private void BeginEdit(PersonEditor editor)
    {
        _loadingEditor = true;
        if (Editor is not null) Editor.PropertyChanged -= OnEditorChanged;
        Editor = editor;
        editor.IsDirty = false;
        editor.PropertyChanged += OnEditorChanged;
        _loadingEditor = false;
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loadingEditor || Editor is null) return;
        if (e.PropertyName is nameof(PersonEditor.IsDirty) or nameof(PersonEditor.Error)) return;
        Editor.IsDirty = true;
        Editor.Error = "";
    }

    private async Task LoadStatsAndSkillsAsync(Employee e)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var year = await weeks.LoadRangeAsync(branch.Id, new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31));
        var mine = year.Where(a => a.EmployeeId == e.Id).ToList();

        var taken = mine.Count(a => a.Kind == AssignmentKind.Vacation);
        StatVacationValue = taken;
        StatVacationMax = Math.Max(1, e.VacationDays);
        StatVacation = $"{taken} von {e.VacationDays} Tagen genommen · {e.VacationDays - taken} übrig";
        StatSick = $"{mine.Count(a => a.Kind == AssignmentKind.Sick)} Krankheitstage {today.Year}";

        var row = HourAccounts.Compute([e], mine, today, branch.Config).FirstOrDefault();
        if (row is null) { StatBalance = e.WeeklyHours > 0 ? "noch keine geplanten Wochen" : "kein Stundenkonto (Aushilfe)"; StatBalanceBrush = Palette.Mid; }
        else
        {
            StatBalance = $"Stundenkonto {(row.Balance > 0 ? "+" : "")}{row.Balance.ToString("0.0", De)} Std";
            StatBalanceBrush = Palette.For(row.Level switch { AccountLevel.Alert => CheckSeverity.Error, AccountLevel.Warning => CheckSeverity.Warning, _ => CheckSeverity.Ok });
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        var skills = await db.Skills.AsNoTracking().Where(s => s.BranchId == branch.Id).OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync();
        var mineIds = (await db.EmployeeSkills.AsNoTracking().Where(l => l.EmployeeId == e.Id).Select(l => l.SkillId).ToListAsync()).ToHashSet();
        _skillLoading = true;
        Skills.Clear();
        foreach (var s in skills) Skills.Add(new SkillToggle(OnSkillToggled, s.Id, s.Name, mineIds.Contains(s.Id)));
        _skillLoading = false;
    }

    private bool _skillLoading;

    private async void OnSkillToggled(SkillToggle toggle, bool on)
    {
        if (_skillLoading || Editor is not { IsNew: false } ed) return;
        await using var db = await dbFactory.CreateDbContextAsync();
        var link = await db.EmployeeSkills.FirstOrDefaultAsync(l => l.EmployeeId == ed.Id && l.SkillId == toggle.SkillId);
        if (on && link is null) db.EmployeeSkills.Add(new EmployeeSkill { EmployeeId = ed.Id, SkillId = toggle.SkillId });
        if (!on && link is not null) db.EmployeeSkills.Remove(link);
        await db.SaveChangesAsync();
    }

    // ------------------------------------------------------------------ Bearbeiten

    [RelayCommand]
    private void NewPerson()
    {
        Tab = 0;
        var dept = Selected?.Employee.DepartmentId ?? Departments.FirstOrDefault()?.Id;   // neue Person landet in der Abteilung der gewählten
        Selected = null;
        BeginEdit(new PersonEditor { DepartmentId = dept });
        Editor!.IsDirty = true;
        Skills.Clear();
        StatVacation = StatSick = StatBalance = "";
        StatVacationValue = 0;
        Message = "Neue Person – Name eintragen und speichern.";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        if (Editor is not { } ed) return;
        if (string.IsNullOrWhiteSpace(ed.LastName)) { ed.Error = "Bitte einen Nachnamen eintragen."; return; }
        if (!TryNumber(ed.WeeklyHours, out var soll)) { ed.Error = "Soll-Stunden: bitte eine Zahl ≥ 0 eingeben (0 = Aushilfe auf Abruf)."; return; }
        if (!int.TryParse(ed.VacationDays, out var vac) || vac < 0) { ed.Error = "Urlaubsanspruch: bitte eine ganze Zahl ≥ 0 eingeben."; return; }
        if (!TryNumber(ed.HourlyRate, out var rate)) { ed.Error = "Stundenlohn: bitte eine Zahl ≥ 0 eingeben."; return; }
        if (!TryNumber(ed.EarningsLimit, out var limit)) { ed.Error = "Verdienstgrenze: bitte eine Zahl ≥ 0 eingeben (0 = keine)."; return; }
        if (Contracts.GroupBy(c => c.ValidFrom.Date).Any(g => g.Count() > 1)) { ed.Error = "Zwei Vertragseinträge haben dasselbe Datum."; return; }
        if (!double.TryParse(ed.CarryHours.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var carry)) { ed.Error = "Übertrag: bitte eine Zahl eingeben."; return; }

        int savedId;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            Employee e;
            if (ed.IsNew)
            {
                var max = await db.Employees.Where(x => x.BranchId == branch.Id && x.DepartmentId == ed.DepartmentId).MaxAsync(x => (int?)x.SortOrder) ?? 0;
                e = new Employee { BranchId = branch.Id, SortOrder = max + 1 };
                db.Employees.Add(e);
            }
            else e = await db.Employees.FirstAsync(x => x.Id == ed.Id);

            e.Salutation = ed.Salutation.Trim(); e.FirstName = ed.FirstName.Trim(); e.LastName = ed.LastName.Trim();
            e.PersonnelNumber = ed.PersonnelNumber.Trim(); e.IsTrainee = ed.IsTrainee; e.Role = ed.Role.Trim();
            e.WeeklyHours = soll; e.VacationDays = vac; e.CarryHours = carry; e.IsActive = ed.IsActive;
            e.HourlyRate = rate; e.MonthlyEarningsLimit = limit;
            e.ProbationEnd = ed.ProbationEnd is { } pe ? DateOnly.FromDateTime(pe) : null;
            e.ContractEnd = ed.ContractEnd is { } ce ? DateOnly.FromDateTime(ce) : null;
            if (e.DepartmentId != ed.DepartmentId && !ed.IsNew)
                e.SortOrder = (await db.Employees.Where(x => x.BranchId == branch.Id && x.DepartmentId == ed.DepartmentId).MaxAsync(x => (int?)x.SortOrder) ?? 0) + 1;
            e.DepartmentId = ed.DepartmentId;
            await db.SaveChangesAsync();
            savedId = e.Id;

            db.Contracts.RemoveRange(await db.Contracts.Where(c => c.EmployeeId == savedId).ToListAsync());
            foreach (var c in Contracts)
                db.Contracts.Add(new EmployeeContract
                {
                    EmployeeId = savedId, ValidFrom = DateOnly.FromDateTime(c.ValidFrom), WeeklyHours = c.WeeklyHours,
                    VacationDays = (int)c.VacationDays, HourlyRate = c.HourlyRate, Note = c.Note.Trim(),
                });
            await db.SaveChangesAsync();
        }

        Message = "Gespeichert.";
        Selected = null;
        await LoadAsync();
        Selected = _items.FirstOrDefault(p => p.Id == savedId);
    }

    private static bool TryNumber(string s, out double v) =>
        double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0;

    [RelayCommand]
    private async Task DiscardAsync()
    {
        if (Selected is not null) await LoadEditorAsync(Selected.Employee);
        else { Editor = null; Message = ""; await LoadAsync(); }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Editor is not { IsNew: false } ed) return;
        var ask = Dialogs.Show($"„{ed.FirstName} {ed.LastName}“ samt allen Plänen, Urlaubsanträgen und Wünschen endgültig löschen?\n\n" +
                                  "Tipp: Wenn die Person nur nicht mehr arbeitet, entferne den Haken bei „Aktiv“ – dann bleiben ihre Daten erhalten.",
            "Person löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.WeekNotes.RemoveRange(db.WeekNotes.Where(n => n.EmployeeId == ed.Id));
            db.Employees.Remove(await db.Employees.FirstAsync(x => x.Id == ed.Id));
            await db.SaveChangesAsync();
        }
        Message = "Person gelöscht.";
        Selected = null;
        await LoadAsync();
    }

    /// <summary>Verschiebt die Person innerhalb ihrer Abteilung – die Reihenfolge gilt im Wochenplan und im Aushang.</summary>
    private async Task MoveAsync(int delta)
    {
        if (Editor is not { IsNew: false } ed) return;
        if (ed.IsDirty) { Message = "Bitte erst speichern oder verwerfen."; return; }
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var members = await db.Employees.Where(x => x.BranchId == branch.Id && x.DepartmentId == ed.DepartmentId)
                .OrderBy(x => x.SortOrder).ThenBy(x => x.LastName).ToListAsync();
            var i = members.FindIndex(m => m.Id == ed.Id);
            var j = i + delta;
            if (i < 0 || j < 0 || j >= members.Count) return;
            (members[i], members[j]) = (members[j], members[i]);
            for (var k = 0; k < members.Count; k++) members[k].SortOrder = k + 1;
            await db.SaveChangesAsync();
        }
        Message = "Reihenfolge geändert.";
        var id = ed.Id;
        Selected = null;
        await LoadAsync();
        Selected = _items.FirstOrDefault(p => p.Id == id);
    }

    [RelayCommand] private Task MoveUpAsync() => MoveAsync(-1);
    [RelayCommand] private Task MoveDownAsync() => MoveAsync(1);

    [RelayCommand]
    private void ShowInPlan()
    {
        if (Selected is { } p) ShowInPlanRequested?.Invoke(p.Employee.LastName);
    }

    [RelayCommand] private Task ImportAsync() => import.RunAsync();

    // ------------------------------------------------------------------ Abteilungen

    [RelayCommand]
    private async Task AddDeptAsync()
    {
        var name = NewDeptName.Trim();
        if (name.Length == 0) { Message = "Bitte einen Namen für die Abteilung eingeben."; return; }
        if (DeptItems.Any(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { Message = "Diese Abteilung gibt es schon."; return; }
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.Departments.Add(new Department { BranchId = branch.Id, Name = name, SortOrder = (DeptItems.Count == 0 ? 0 : DeptItems.Max(d => d.SortOrder)) + 1 });
            await db.SaveChangesAsync();
        }
        NewDeptName = "";
        Message = "Abteilung angelegt.";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SaveDeptsAsync()
    {
        if (DeptItems.Select(d => d.Name.Trim().ToLowerInvariant()).Distinct().Count() != DeptItems.Count || DeptItems.Any(d => d.Name.Trim().Length == 0))
        { Message = "Abteilungsnamen müssen eindeutig und nicht leer sein."; return; }
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            foreach (var d in DeptItems)
            {
                var entity = await db.Departments.FirstAsync(x => x.Id == d.Id);
                entity.Name = d.Name.Trim();
                entity.CountsAsSales = d.CountsAsSales;
            }
            await db.SaveChangesAsync();
        }
        Message = "Abteilungen gespeichert.";
        await LoadAsync();
    }

    private async Task MoveDeptAsync(DeptItem? d, int delta)
    {
        if (d is null) return;
        var i = DeptItems.IndexOf(d);
        var j = i + delta;
        if (j < 0 || j >= DeptItems.Count) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var list = await db.Departments.Where(x => x.BranchId == branch.Id).OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync();
            (list[i], list[j]) = (list[j], list[i]);
            for (var k = 0; k < list.Count; k++) list[k].SortOrder = k + 1;
            await db.SaveChangesAsync();
        }
        await LoadAsync();
    }

    [RelayCommand] private Task MoveDeptUpAsync(DeptItem? d) => MoveDeptAsync(d, -1);
    [RelayCommand] private Task MoveDeptDownAsync(DeptItem? d) => MoveDeptAsync(d, 1);

    [RelayCommand]
    private async Task DeleteDeptAsync(DeptItem? d)
    {
        if (d is null) return;
        var ask = Dialogs.Show(d.Members == 0
                ? $"Abteilung „{d.Name}“ löschen?"
                : $"Abteilung „{d.Name}“ löschen? Die {d.Members} Person(en) darin bleiben erhalten, stehen dann aber ohne Abteilung.",
            "Abteilung löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.Departments.Remove(await db.Departments.FirstAsync(x => x.Id == d.Id));
            await db.SaveChangesAsync();
        }
        Message = "Abteilung gelöscht.";
        await LoadAsync();
    }
}
