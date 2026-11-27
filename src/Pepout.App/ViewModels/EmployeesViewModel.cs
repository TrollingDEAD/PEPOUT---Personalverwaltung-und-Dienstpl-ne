using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.App.Services;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

/// <summary>Eine Seite der Hauptnavigation; wird beim Anzeigen aktualisiert.</summary>
public interface IPage
{
    Task OnShownAsync();
}

public partial class EmployeesViewModel(IDbContextFactory<PepoutDbContext> dbFactory, BranchContext branch, ImportWorkflow import)
    : ObservableObject, IPage
{
    public ObservableCollection<Employee> Employees { get; } = [];
    public ObservableCollection<Department> Departments { get; } = [];

    [ObservableProperty] private Employee? _selected;
    [ObservableProperty] private string _status = "";

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        Departments.Clear();
        foreach (var d in await db.Departments.AsNoTracking().Where(d => d.BranchId == branch.Id).OrderBy(d => d.SortOrder).ToListAsync())
            Departments.Add(d);

        Employees.Clear();
        foreach (var e in (await db.Employees.AsNoTracking().Where(e => e.BranchId == branch.Id).ToListAsync())
                     .OrderBy(e => Departments.FirstOrDefault(d => d.Id == e.DepartmentId)?.SortOrder ?? int.MaxValue)
                     .ThenBy(e => e.SortOrder).ThenBy(e => e.LastName, StringComparer.CurrentCulture))
            Employees.Add(e);
        Status = $"{Employees.Count} Mitarbeiter in {branch.Current.Name}";
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var e = new Employee
        {
            BranchId = branch.Id,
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

    [RelayCommand] private Task ImportAsync() => import.RunAsync();
}
