using Pepout.App.Services;
using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public class SkillRow(Employee employee, string department, int sectionIndex, Dictionary<int, bool> has, Dictionary<int, DateOnly> expiry)
{
    /// <summary>Ablaufdatum je Fähigkeit (nur wenn befristet).</summary>
    public Dictionary<int, DateOnly> Expiry { get; } = expiry;
    public Employee Employee { get; } = employee;
    public string Department { get; } = department;
    public int SectionIndex { get; } = sectionIndex;
    public Dictionary<int, bool> Has { get; } = has;
}

/// <summary>Eine Fähigkeit zum Bearbeiten.</summary>
public partial class SkillItem : ObservableObject
{
    public int Id { get; set; }
    public int SortOrder { get; set; }
    [ObservableProperty] private string _name = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Short))] private double _minPresent;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HoldersText), nameof(Short))] private int _holders;
    public string HoldersText => $"{Holders} {(Holders == 1 ? "Person" : "Personen")}";
    public bool Short => MinPresent > 0 && Holders < MinPresent;
}

/// <summary>Fähigkeiten und wer sie kann. Daraus prüft der Wochen-Check Kasse, Abschluss und die Mindestanzahl je Fähigkeit.</summary>
public partial class SkillsViewModel(IDbContextFactory<PepoutDbContext> dbFactory, BranchContext branch) : ObservableObject, IPage
{
    [ObservableProperty] private int _tab;   // 0 Matrix, 1 Verwalten
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _message = "";

    public ObservableCollection<SkillItem> Skills { get; } = [];
    public ObservableCollection<SkillRow> Rows { get; } = [];
    public ObservableCollection<StatChip> Stats { get; } = [];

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
        var linkRows = await db.EmployeeSkills.AsNoTracking().Where(l => ids.Contains(l.EmployeeId)).ToListAsync();
        var links = linkRows.Select(l => (l.EmployeeId, l.SkillId)).ToHashSet();
        var expiries = linkRows.Where(l => l.ExpiresOn is not null).ToDictionary(l => (l.EmployeeId, l.SkillId), l => l.ExpiresOn!.Value);
        var sections = employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct().ToList();

        Skills.Clear();
        foreach (var s in skills)
            Skills.Add(new SkillItem
            {
                Id = s.Id, Name = s.Name, MinPresent = s.MinPresent, SortOrder = s.SortOrder,
                Holders = employees.Count(e => links.Contains((e.Id, s.Id))),
            });

        Rows.Clear();
        foreach (var e in employees)
            Rows.Add(new SkillRow(e, e.Department?.Name ?? "Ohne Abteilung", sections.IndexOf(e.Department?.Name ?? "Ohne Abteilung"),
                skills.ToDictionary(s => s.Id, s => links.Contains((e.Id, s.Id))),
                skills.Where(s => expiries.ContainsKey((e.Id, s.Id))).ToDictionary(s => s.Id, s => expiries[(e.Id, s.Id)])));

        var cashName = branch.Config.CashSkill;
        var uncovered = Skills.Count(s => s.Holders == 0);
        var short_ = Skills.Count(s => s.Short);
        Stats.Clear();
        Stats.Add(new StatChip("Fähigkeiten", Skills.Count.ToString(), Palette.Mid));
        Stats.Add(new StatChip("Ohne Qualifizierte", uncovered.ToString(), uncovered == 0 ? Palette.Ok : Palette.Warn));
        Stats.Add(new StatChip("Unter Mindestanzahl", short_.ToString(), short_ == 0 ? Palette.Ok : Palette.Error));
        if (Skills.FirstOrDefault(s => s.Name.Equals(cashName, StringComparison.OrdinalIgnoreCase)) is { } cash)
            Stats.Add(new StatChip(cash.Name, cash.HoldersText, cash.Holders == 0 ? Palette.Error : Palette.Ok));

        Rebuilt?.Invoke();
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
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
        Tab = 0;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        if (Skills.Any(s => string.IsNullOrWhiteSpace(s.Name)) ||
            Skills.Select(s => s.Name.Trim().ToLowerInvariant()).Distinct().Count() != Skills.Count)
        { Message = "Namen müssen eindeutig und nicht leer sein."; return; }

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            foreach (var s in Skills)
            {
                var e = await db.Skills.FirstAsync(x => x.Id == s.Id);
                e.Name = s.Name.Trim();
                e.MinPresent = (int)Math.Max(0, s.MinPresent);
            }
            await db.SaveChangesAsync();
        }
        Message = "Gespeichert – der Wochen-Check nutzt die neuen Mindestanzahlen sofort.";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteAsync(SkillItem? skill)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        if (skill is null) return;
        var ask = Dialogs.Show($"Fähigkeit „{skill.Name}“ löschen? Die Zuordnungen gehen verloren.", "Löschen",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.Skills.Remove(await db.Skills.FirstAsync(s => s.Id == skill.Id));
            await db.SaveChangesAsync();
        }
        await LoadAsync();
    }

    /// <summary>Setzt oder entfernt das Ablaufdatum einer Qualifikation (z. B. Ersthelfer-Schein).</summary>
    public async Task SetExpiryAsync(SkillRow row, int skillId, DateOnly? date)
    {
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var link = await db.EmployeeSkills.FirstOrDefaultAsync(l => l.EmployeeId == row.Employee.Id && l.SkillId == skillId);
            if (link is null) { Message = "Das Ablaufdatum gilt nur für Personen, die die Fähigkeit haben – erst ankreuzen."; return; }
            link.ExpiresOn = date;
            await db.SaveChangesAsync();
        }
        Message = date is null ? "Ablaufdatum entfernt." : $"Gilt bis {date:dd.MM.yyyy} – danach zählt die Fähigkeit im Wochen-Check nicht mehr.";
        await LoadAsync();
    }

    public async Task ToggleAsync(SkillRow row, int skillId, bool on)
    {
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var link = await db.EmployeeSkills.FirstOrDefaultAsync(l => l.EmployeeId == row.Employee.Id && l.SkillId == skillId);
            if (on && link is null) db.EmployeeSkills.Add(new EmployeeSkill { EmployeeId = row.Employee.Id, SkillId = skillId });
            if (!on && link is not null) db.EmployeeSkills.Remove(link);
            await db.SaveChangesAsync();
        }
        row.Has[skillId] = on;
        if (Skills.FirstOrDefault(s => s.Id == skillId) is { } skill)
            skill.Holders += on ? 1 : -1;
        Rebuilt?.Invoke();
    }
}

