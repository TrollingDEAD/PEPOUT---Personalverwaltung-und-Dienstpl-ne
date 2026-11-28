using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public record AuditRow(string When, string User, string Action, string What, string Kind);

/// <summary>Änderungsprotokoll: wer hat wann was geändert. Nur für die Leitung.</summary>
public partial class AuditViewModel(IDbContextFactory<PepoutDbContext> dbFactory) : ObservableObject, IPage
{
    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private int _kind;         // 0 alles, 1 Dienste, 2 Urlaub, 3 Personal, 4 Einstellungen
    [ObservableProperty] private int _days = 30;
    [ObservableProperty] private string _summary = "";

    public ObservableCollection<AuditRow> Rows { get; } = [];

    partial void OnFilterChanged(string value) => _ = LoadAsync();
    partial void OnKindChanged(int value) => _ = LoadAsync();
    partial void OnDaysChanged(int value) => _ = LoadAsync();

    public Task OnShownAsync() => LoadAsync();

    private static string KindOf(string entity) => entity switch
    {
        "ShiftAssignment" or "TimeBooking" or "PlanPublication" or "SwapOffer" => "Dienste",
        "VacationRequest" or "VacationBlock" => "Urlaub",
        "Employee" or "EmployeeContract" or "Skill" => "Personal",
        _ => "Einstellungen",
    };

    private static string Label(string entity) => entity switch
    {
        "ShiftAssignment" => "Dienst", "TimeBooking" => "Zeitbuchung", "PlanPublication" => "Veröffentlichung", "SwapOffer" => "Tauschbörse",
        "VacationRequest" => "Urlaubsantrag", "VacationBlock" => "Urlaubssperre", "Employee" => "Mitarbeiter", "EmployeeContract" => "Vertrag",
        "Branch" => "Filiale", "AppUser" => "Benutzer", "Department" => "Abteilung", "Skill" => "Fähigkeit", "ShiftType" => "Schichtvorlage", _ => entity,
    };

    [RelayCommand]
    public async Task LoadAsync()
    {
        var since = DateTime.Now.AddDays(-Math.Max(1, Days));
        await using var db = await dbFactory.CreateDbContextAsync();
        var raw = await db.AuditLog.AsNoTracking().Where(a => a.At >= since).OrderByDescending(a => a.At).Take(3000).ToListAsync();
        var f = Filter.Trim();
        var kindName = Kind switch { 1 => "Dienste", 2 => "Urlaub", 3 => "Personal", 4 => "Einstellungen", _ => "" };
        var rows = raw.Where(a => kindName == "" || KindOf(a.Entity) == kindName)
            .Where(a => f.Length == 0 || a.Summary.Contains(f, StringComparison.CurrentCultureIgnoreCase) || a.User.Contains(f, StringComparison.CurrentCultureIgnoreCase))
            .Take(500).Select(a => new AuditRow(a.At.ToString("dd.MM.yy HH:mm"), a.User, a.Action, $"{Label(a.Entity)}: {a.Summary}", KindOf(a.Entity))).ToList();
        Rows.Clear();
        foreach (var r in rows) Rows.Add(r);
        Summary = $"{rows.Count} Einträge der letzten {Days} Tage" + (raw.Count >= 3000 ? " (die neuesten 3000 durchsucht)" : "");
    }
}
