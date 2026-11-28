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

public record VariantItem(string Name, bool IsSelected);

public partial class StdCell(StandardWeeksViewModel vm, StdRow row, int day) : ObservableObject
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private ShiftEntry _entry = ShiftEntry.Unplanned;
    public StdRow Row { get; } = row;
    public int Day { get; } = day;
    public ShiftEntry Entry => _entry;

    public string Text
    {
        get => ShiftParser.Format(_entry);
        set => vm.TryEdit(this, value);
    }

    public Brush Background => Palette.For(_entry, vm.Config);
    public string HoursText => _entry.HasTimes ? _entry.NetHours.ToString("0.0", De) : "";

    public void Set(ShiftEntry e)
    {
        _entry = e;
        Refresh();
    }

    public void Refresh() => Application.Current.Dispatcher.BeginInvoke(() =>
    {
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(Background));
        OnPropertyChanged(nameof(HoursText));
    });
}

public partial class StdRow(Employee employee, string section, int sectionIndex) : ObservableObject
{
    public Employee Employee { get; } = employee;
    public string Title => Employee.DisplayName;
    public string Section { get; } = section;
    public int SectionIndex { get; } = sectionIndex;
    public StdCell[] Cells { get; set; } = [];
    public string Initial => string.IsNullOrWhiteSpace(Employee.LastName) ? "?" : Employee.LastName.Trim()[..1].ToUpperInvariant();
    public string SubText => Employee.WeeklyHours > 0 ? $"Soll {Employee.WeeklyHours:0.#} Std" : "Aushilfe auf Abruf";

    [ObservableProperty] private string _sumText = "";
    [ObservableProperty] private string _deltaText = "";
    [ObservableProperty] private double _hoursValue;
    [ObservableProperty] private double _sollValue;
    [ObservableProperty] private Brush _hoursBrush = Palette.Ok;
}

/// <summary>Typische Woche A und B je Person. Der Wochenplan füllt damit leere Felder.</summary>
public partial class StandardWeeksViewModel(IDbContextFactory<PepoutDbContext> dbFactory, WeekRepository weeks, BranchContext branch, PlanViewModel plan)
    : ObservableObject, IPage
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private List<ShiftType> _templates = [];

    public BranchConfig Config => branch.Config;
    public ObservableCollection<StdRow> Rows { get; } = [];
    public CoverageCell[] Coverage { get; } = Enumerable.Range(0, 7).Select(_ => new CoverageCell()).ToArray();
    [ObservableProperty] private string _variant = "A";
    [ObservableProperty] private string _newVariantName = "";
    private readonly HashSet<string> _extraVariants = [];

    public ObservableCollection<VariantItem> Variants { get; } = [];
    public bool CanDeleteVariant => Variant is not ("A" or "B");
    [ObservableProperty] private string _message = "";

    public string[] DayHeads { get; } = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];

    /// <summary>Raster muss neu aufgebaut werden (neue Daten, andere Variante).</summary>
    public event Action? Rebuilt;

    public string Summary => Rows.Count == 0 ? "" :
        $"{Rows.Count} Personen · {Rows.Sum(r => r.HoursValue).ToString("0", De)} Std geplant · {Rows.Sum(r => r.Cells.Count(c => c.Entry.Kind != AssignmentKind.Unplanned))} Felder belegt";

    partial void OnVariantChanged(string value)
    {
        OnPropertyChanged(nameof(CanDeleteVariant));
        _ = LoadAsync();
    }

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        await using var db = await dbFactory.CreateDbContextAsync();
        _templates = await db.ShiftTypes.AsNoTracking().Where(t => t.BranchId == branch.Id).ToListAsync();
        var ids = employees.Select(e => e.Id).ToList();
        var entries = await db.StandardWeek.AsNoTracking().Where(s => s.Variant == Variant && ids.Contains(s.EmployeeId)).ToListAsync();
        var sections = employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct().ToList();

        Rows.Clear();
        foreach (var e in employees)
        {
            var name = e.Department?.Name ?? "Ohne Abteilung";
            var row = new StdRow(e, name, sections.IndexOf(name));
            row.Cells = Enumerable.Range(0, 7).Select(d =>
            {
                var c = new StdCell(this, row, d);
                var s = entries.FirstOrDefault(x => x.EmployeeId == e.Id && x.Day == d);
                c.Set(s?.ToEntry() ?? ShiftEntry.Unplanned);
                return c;
            }).ToArray();
            Rows.Add(row);
        }
        await RefreshVariantsAsync();
        Recompute();
        Rebuilt?.Invoke();
    }

    /// <summary>Summen je Person und Besetzung je Tag neu berechnen.</summary>
    private void Recompute()
    {
        var warn = Math.Max(0.5, Config.WeekDiffWarn);
        foreach (var row in Rows)
        {
            var soll = row.Employee.WeeklyHours;
            var hours = WeekHours.Calculate(row.Cells.Select(c => c.Entry), soll);
            row.HoursValue = hours;
            row.SollValue = soll;
            row.SumText = hours == 0 && soll == 0 ? "" : soll > 0 ? $"{hours.ToString("0.0", De)} / {soll:0.#}" : hours.ToString("0.0", De);
            var delta = hours - soll;
            row.DeltaText = soll <= 0 ? "" : (delta > 0 ? "+" : "") + delta.ToString("0.0", De);
            row.HoursBrush = soll <= 0 ? Palette.Ok : Math.Abs(delta) <= warn ? Palette.Ok : Math.Abs(delta) <= warn * 2.5 ? Palette.Warn : Palette.Error;
        }

        for (var d = 0; d < 7; d++)
        {
            int early = 0, mid = 0, late = 0, vac = 0;
            foreach (var row in Rows)
            {
                var e = row.Cells[d].Entry;
                if (e.Kind == AssignmentKind.Vacation) vac++;
                if (e.Kind == AssignmentKind.Through) { early++; late++; continue; }
                if (e.Kind != AssignmentKind.Work || row.Employee.Department is not { CountsAsSales: true }) continue;
                switch (ShiftClassifier.Classify(e, Config))
                {
                    case ShiftClass.Early: early++; break;
                    case ShiftClass.Late: late++; break;
                    default: mid++; break;
                }
            }
            Coverage[d].Early = early; Coverage[d].Mid = mid; Coverage[d].Late = late; Coverage[d].Vacation = vac;
        }
        OnPropertyChanged(nameof(Summary));
    }

    public void TryEdit(StdCell cell, string value)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        var entry = ShiftParser.Parse(value, _templates);
        if (entry is null)
        {
            Message = $"„{value}“ nicht erkannt. Beispiele: 9:30-18:00, 1, 2, u, frei, d";
            cell.Refresh();
            return;
        }
        Message = "";
        cell.Set(entry);
        Recompute();
        _ = SaveAsync(cell.Row.Employee.Id, cell.Day, entry);
    }

    private async Task SaveAsync(int employeeId, int day, ShiftEntry entry)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = Variant;
        var existing = await db.StandardWeek.FirstOrDefaultAsync(s => s.EmployeeId == employeeId && s.Variant == v && s.Day == day);
        if (entry.Kind == AssignmentKind.Unplanned) { if (existing is not null) db.StandardWeek.Remove(existing); }
        else
        {
            if (existing is null) db.StandardWeek.Add(existing = new StandardWeekEntry { EmployeeId = employeeId, Variant = v, Day = day });
            existing.Apply(entry);
        }
        await db.SaveChangesAsync();
    }

    [RelayCommand]
    private void SetVariant(string v) => Variant = v;

    [RelayCommand]
    private void AddVariant()
    {
        var name = NewVariantName.Trim();
        if (name.Length == 0) { Message = "Bitte einen Namen für die Vorlage eingeben, z. B. „Sommer“."; return; }
        if (name.Length > 30) { Message = "Der Name darf höchstens 30 Zeichen haben."; return; }
        if (Variants.Any(v => v.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))) { Message = "Diese Vorlage gibt es schon."; return; }
        _extraVariants.Add(name);
        NewVariantName = "";
        Message = $"Vorlage „{name}“ angelegt – trage die Woche ein oder übernimm sie aus dem Wochenplan.";
        Variant = name;
    }

    [RelayCommand]
    private async Task DeleteVariantAsync()
    {
        if (!CanDeleteVariant) return;
        var name = Variant;
        var ask = Dialogs.Show($"Vorlage „{name}“ löschen?", "Löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.StandardWeek.RemoveRange(await db.StandardWeek.Where(s => s.Variant == name).ToListAsync());
            await db.SaveChangesAsync();
        }
        _extraVariants.Remove(name);
        Variant = "A";
    }

    private async Task RefreshVariantsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var stored = await db.StandardWeek.AsNoTracking().Select(s => s.Variant).Distinct().ToListAsync();
        var all = new List<string> { "A", "B" };
        all.AddRange(stored.Concat(_extraVariants).Where(n => n is not ("A" or "B")).Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));
        if (!all.Contains(Variant)) all.Add(Variant);
        Variants.Clear();
        foreach (var n in all) Variants.Add(new VariantItem(n, n == Variant));
    }

    /// <summary>Übernimmt die im Wochenplan gezeigte Woche als Standardwoche der gewählten Variante.</summary>
    [RelayCommand]
    private async Task TakeFromPlanAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        var data = await weeks.LoadAsync(branch.Id, plan.Monday);
        var v = Variant;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var ids = data.Employees.Select(e => e.Id).ToList();
            db.StandardWeek.RemoveRange(await db.StandardWeek.Where(s => s.Variant == v && ids.Contains(s.EmployeeId)).ToListAsync());
            foreach (var a in data.Assignments)
            {
                var s = new StandardWeekEntry { EmployeeId = a.EmployeeId, Variant = v, Day = a.Date.DayNumber - plan.Monday.DayNumber };
                s.Apply(a.ToEntry());
                db.StandardWeek.Add(s);
            }
            await db.SaveChangesAsync();
        }
        Message = $"Standardwoche {v} aus {plan.Title} übernommen. Urlaub und Krankheit solltest du bei Bedarf bereinigen.";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ClearAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        var ask = Dialogs.Show($"Standardwoche {Variant} komplett leeren?", "Leeren", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;
        var v = Variant;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var ids = Rows.Select(r => r.Employee.Id).ToList();
            db.StandardWeek.RemoveRange(await db.StandardWeek.Where(s => s.Variant == v && ids.Contains(s.EmployeeId)).ToListAsync());
            await db.SaveChangesAsync();
        }
        await LoadAsync();
    }
}
