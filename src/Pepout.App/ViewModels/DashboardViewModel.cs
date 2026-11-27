using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.App.Services;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

/// <summary>Cockpit: was ist heute los, was braucht diese Woche Aufmerksamkeit, wer ist demnächst im Urlaub.</summary>
public partial class DashboardViewModel(
    WeekRepository weeks, IDbContextFactory<PepoutDbContext> dbFactory, BranchContext branch, ImportWorkflow import)
    : ObservableObject, IPage
{
    private static readonly CultureInfo De = new("de-DE");

    [ObservableProperty] private string _today = "";
    [ObservableProperty] private int _activeEmployees;
    [ObservableProperty] private int _issueCount;
    [ObservableProperty] private int _onDutyCount;
    [ObservableProperty] private int _onVacationToday;
    [ObservableProperty] private string _weekTitle = "";

    public ObservableCollection<string> OnDuty { get; } = [];
    public ObservableCollection<string> UpcomingVacations { get; } = [];
    public ObservableCollection<string> Issues { get; } = [];

    /// <summary>Schlüssel der Zielseite: "plan", "posting", "employees".</summary>
    public event Action<string>? NavigateRequested;

    public async Task OnShownAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var monday = WeekMath.MondayOf(today);
        var data = await weeks.LoadAsync(branch.Id, monday);

        Today = today.ToString("dddd, dd. MMMM yyyy", De);
        WeekTitle = $"KW {WeekMath.IsoWeek(monday)}";
        ActiveEmployees = data.Employees.Count;

        var todays = data.Assignments.Where(a => a.Date == today).ToList();
        var byId = data.Employees.ToDictionary(e => e.Id);
        OnDuty.Clear();
        foreach (var a in todays.Where(a => a.IsWork).OrderBy(a => a.Start))
            if (byId.TryGetValue(a.EmployeeId, out var e))
                OnDuty.Add($"{e.DisplayName}  ·  {ShiftParser.FormatPosting(a.ToEntry())}");
        OnDutyCount = OnDuty.Count;
        OnVacationToday = todays.Count(a => a.Kind == AssignmentKind.Vacation);

        var results = WeekChecker.Run(new WeekContext(monday, branch.Config, data.Employees, data.Assignments, data.Extras));
        Issues.Clear();
        foreach (var r in results.Where(r => r.Severity != CheckSeverity.Ok)) Issues.Add($"{r.Title}: {r.Count}");
        IssueCount = results.Where(r => r.Severity != CheckSeverity.Ok).Sum(r => r.Count);

        await LoadVacationsAsync(today, byId);
    }

    private async Task LoadVacationsAsync(DateOnly today, Dictionary<int, Employee> employees)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var until = today.AddDays(28);
        var ids = employees.Keys.ToList();
        var days = await db.Assignments.AsNoTracking()
            .Where(a => a.Kind == AssignmentKind.Vacation && a.Date >= today && a.Date <= until && ids.Contains(a.EmployeeId))
            .OrderBy(a => a.Date).ToListAsync();

        UpcomingVacations.Clear();
        foreach (var g in days.GroupBy(a => a.EmployeeId).OrderBy(g => g.Min(a => a.Date)))
        {
            var dates = g.Select(a => a.Date).OrderBy(d => d).ToList();
            var start = dates[0];
            var prev = start;
            var parts = new List<string>();
            foreach (var d in dates.Skip(1).Append(DateOnly.MaxValue))
            {
                if (d != DateOnly.MaxValue && d.DayNumber - prev.DayNumber <= 1) { prev = d; continue; }
                parts.Add(start == prev ? $"{start:dd.MM.}" : $"{start:dd.MM.}–{prev:dd.MM.}");
                start = d; prev = d;
            }
            UpcomingVacations.Add($"{employees[g.Key].DisplayName}  ·  {string.Join(", ", parts)}");
        }
    }

    [RelayCommand] private void OpenPlan() => NavigateRequested?.Invoke("plan");
    [RelayCommand] private void OpenPosting() => NavigateRequested?.Invoke("posting");
    [RelayCommand] private Task ImportAsync() => import.RunAsync();
}
