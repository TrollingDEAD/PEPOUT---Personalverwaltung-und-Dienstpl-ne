using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public class SickRow(string name, string department, int[] months)
{
    public string Name { get; } = name;
    public string Department { get; } = department;
    public int[] Months { get; } = months;
    public int Total => Months.Sum();
}

/// <summary>Krankenstand je Person und Monat, abgeleitet aus den Plan-Einträgen "KRANK". Enthält Gesundheitsdaten.</summary>
public partial class SickViewModel(WeekRepository weeks, BranchContext branch) : ObservableObject, IPage
{
    [ObservableProperty] private int _year = DateTime.Today.Year;

    public ObservableCollection<SickRow> Rows { get; } = [];
    public ObservableCollection<string> CurrentlySick { get; } = [];
    [ObservableProperty] private int _totalDays;

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand] private Task PrevYearAsync() { Year--; return LoadAsync(); }
    [RelayCommand] private Task NextYearAsync() { Year++; return LoadAsync(); }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        var data = (await weeks.LoadRangeAsync(branch.Id, new DateOnly(Year, 1, 1), new DateOnly(Year, 12, 31)))
            .Where(a => a.Kind == AssignmentKind.Sick).ToList();

        Rows.Clear();
        foreach (var e in employees)
        {
            var months = new int[12];
            foreach (var a in data.Where(a => a.EmployeeId == e.Id)) months[a.Date.Month - 1]++;
            if (months.Sum() > 0) Rows.Add(new SickRow(e.DisplayName, e.Department?.Name ?? "", months));
        }
        TotalDays = data.Count;

        var today = DateOnly.FromDateTime(DateTime.Today);
        CurrentlySick.Clear();
        foreach (var a in data.Where(a => a.Date == today))
            if (employees.FirstOrDefault(e => e.Id == a.EmployeeId) is { } emp) CurrentlySick.Add(emp.DisplayName);
    }
}
