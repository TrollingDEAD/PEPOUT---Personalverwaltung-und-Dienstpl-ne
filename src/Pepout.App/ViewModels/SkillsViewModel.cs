using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public class SkillRow(Employee employee, string department, Dictionary<int, bool> has)
{
    public Employee Employee { get; } = employee;
    public string Department { get; } = department;
    public Dictionary<int, bool> Has { get; } = has;
}

/// <summary>Fähigkeiten und wer sie kann. Daraus prüft der Wochen-Check Kasse, Abschluss und Mindestanzahl.</summary>
public partial class SkillsViewModel(IDbContextFactory<PepoutDbContext> dbFactory, BranchContext branch) : ObservableObject, IPage
{
    public ObservableCollection<Skill> Skills { get; } = [];
    public ObservableCollection<SkillRow> Rows { get; } = [];

    [ObservableProperty] private Skill? _selected;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _message = "";

    /// <summary>Spalten der Matrix müssen neu aufgebaut werden.</summary>
    public event Action? Rebuilt;

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var skills = await db.Skills.AsNoTracking().Where(s => s.BranchId == branch.Id).OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync();
        var employees = (await db.Employees.AsNoTracking().Include(e => e.Department)
                .Where(e => e.BranchId == branch.Id && e.IsActive).ToListAsync())
            .OrderBy(e => e.Department?.SortOrder ?? int.MaxValue).ThenBy(e => e.SortOrder).ThenBy(e => e.LastName).ToList();
        var ids = employees.Select(e => e.Id).ToList();
        var links = (await db.EmployeeSkills.AsNoTracking().Where(l => ids.Contains(l.EmployeeId)).ToListAsync())
            .Select(l => (l.EmployeeId, l.SkillId)).ToHashSet();

        Skills.Clear();
        foreach (var s in skills) Skills.Add(s);
        Rows.Clear();
        foreach (var e in employees)
            Rows.Add(new SkillRow(e, e.Department?.Name ?? "", skills.ToDictionary(s => s.Id, s => links.Contains((e.Id, s.Id)))));
        Rebuilt?.Invoke();
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var name = NewName.Trim();
        if (name == "") { Message = "Bitte einen Namen eingeben."; return; }
        if (Skills.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { Message = "Diese Fähigkeit gibt es schon."; return; }
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.Skills.Add(new Skill { BranchId = branch.Id, Name = name, SortOrder = Skills.Count == 0 ? 1 : Skills.Max(s => s.SortOrder) + 1 });
            await db.SaveChangesAsync();
        }
        NewName = "";
        Message = "Fähigkeit angelegt – in der Matrix ankreuzen, wer sie kann.";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.Skills.UpdateRange(Skills);
            await db.SaveChangesAsync();
        }
        Message = "Gespeichert.";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Selected is null) return;
        var ask = MessageBox.Show($"Fähigkeit „{Selected.Name}“ löschen? Die Zuordnungen gehen verloren.", "Löschen",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.Skills.Remove(await db.Skills.FirstAsync(s => s.Id == Selected.Id));
            await db.SaveChangesAsync();
        }
        await LoadAsync();
    }

    public async Task ToggleAsync(SkillRow row, int skillId, bool on)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var link = await db.EmployeeSkills.FirstOrDefaultAsync(l => l.EmployeeId == row.Employee.Id && l.SkillId == skillId);
        if (on && link is null) db.EmployeeSkills.Add(new EmployeeSkill { EmployeeId = row.Employee.Id, SkillId = skillId });
        if (!on && link is not null) db.EmployeeSkills.Remove(link);
        await db.SaveChangesAsync();
        row.Has[skillId] = on;
    }
}
