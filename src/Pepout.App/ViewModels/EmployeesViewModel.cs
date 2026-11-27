using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class EmployeesViewModel(IDbContextFactory<PepoutDbContext> dbFactory) : ObservableObject
{
    public ObservableCollection<Employee> Employees { get; } = [];
    public ObservableCollection<Department> Departments { get; } = [];

    [ObservableProperty] private Employee? _selected;
    [ObservableProperty] private string _status = "";

    [RelayCommand]
    public async Task LoadAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        Departments.Clear();
        foreach (var d in await db.Departments.AsNoTracking().OrderBy(d => d.SortOrder).ToListAsync()) Departments.Add(d);

        Employees.Clear();
        foreach (var e in await db.Employees.AsNoTracking().OrderBy(e => e.DepartmentId).ThenBy(e => e.SortOrder).ThenBy(e => e.LastName).ToListAsync())
            Employees.Add(e);
        Status = $"{Employees.Count} Mitarbeiter";
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var e = new Employee
        {
            LastName = "Neu",
            SortOrder = Employees.Count == 0 ? 1 : Employees.Max(x => x.SortOrder) + 1,
            DepartmentId = Departments.FirstOrDefault()?.Id,
        };
        db.Employees.Add(e);
        await db.SaveChangesAsync();
        Employees.Add(e);
        Selected = e;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        db.Employees.UpdateRange(Employees);
        await db.SaveChangesAsync();
        Status = "Gespeichert";
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Selected is null) return;
        var ask = MessageBox.Show($"„{Selected.DisplayName}“ samt allen Dienstplaneinträgen löschen?\n(Zum Ausblenden stattdessen „Aktiv“ abwählen.)",
            "Löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;

        await using var db = await dbFactory.CreateDbContextAsync();
        db.Employees.Remove(Selected);
        await db.SaveChangesAsync();
        Employees.Remove(Selected);
    }
}
