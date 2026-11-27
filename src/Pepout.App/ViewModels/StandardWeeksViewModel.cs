using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class StdCell(StandardWeeksViewModel vm, StdRow row, int day) : ObservableObject
{
    private ShiftEntry _entry = ShiftEntry.Unplanned;
    public StdRow Row { get; } = row;
    public int Day { get; } = day;
    public ShiftEntry Entry => _entry;

    public string Text
    {
        get => ShiftParser.Format(_entry);
        set => vm.TryEdit(this, value);
    }

    public void Set(ShiftEntry e)
    {
        _entry = e;
        OnPropertyChanged(nameof(Text));
    }

    public void Refresh() => Application.Current.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(Text)));
}

public class StdRow(Employee employee)
{
    public Employee Employee { get; } = employee;
    public string Title => Employee.DisplayName;
    public StdCell[] Cells { get; set; } = [];
}

/// <summary>Typische Woche A und B je Person. Der Wochenplan füllt damit leere Felder.</summary>
public partial class StandardWeeksViewModel(IDbContextFactory<PepoutDbContext> dbFactory, WeekRepository weeks, BranchContext branch, PlanViewModel plan)
    : ObservableObject, IPage
{
    private List<ShiftType> _templates = [];

    public static IReadOnlyList<string> VariantList { get; } = ["A", "B"];
    public ObservableCollection<StdRow> Rows { get; } = [];
    [ObservableProperty] private string _variant = "A";
    [ObservableProperty] private string _message = "";

    public string[] DayHeads { get; } = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];

    partial void OnVariantChanged(string value) => _ = LoadAsync();

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        await using var db = await dbFactory.CreateDbContextAsync();
        _templates = await db.ShiftTypes.AsNoTracking().Where(t => t.BranchId == branch.Id).ToListAsync();
        var ids = employees.Select(e => e.Id).ToList();
        var entries = await db.StandardWeek.AsNoTracking().Where(s => s.Variant == Variant && ids.Contains(s.EmployeeId)).ToListAsync();

        Rows.Clear();
        foreach (var e in employees)
        {
            var row = new StdRow(e);
            row.Cells = Enumerable.Range(0, 7).Select(d =>
            {
                var c = new StdCell(this, row, d);
                var s = entries.FirstOrDefault(x => x.EmployeeId == e.Id && x.Day == d);
                c.Set(s?.ToEntry() ?? ShiftEntry.Unplanned);
                return c;
            }).ToArray();
            Rows.Add(row);
        }
    }

    public void TryEdit(StdCell cell, string value)
    {
        var entry = ShiftParser.Parse(value, _templates);
        if (entry is null)
        {
            Message = $"„{value}“ nicht erkannt. Beispiele: 9:30-18:00, 1, 2, u, frei, d";
            cell.Refresh();
            return;
        }
        Message = "";
        cell.Set(entry);
        cell.Refresh();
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

    /// <summary>Übernimmt die im Wochenplan gezeigte Woche als Standardwoche der gewählten Variante.</summary>
    [RelayCommand]
    private async Task TakeFromPlanAsync()
    {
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
        var ask = MessageBox.Show($"Standardwoche {Variant} komplett leeren?", "Leeren", MessageBoxButton.YesNo, MessageBoxImage.Warning);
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
