using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class PersonCheck(Employee employee) : ObservableObject
{
    public Employee Employee { get; } = employee;
    public string Name => Employee.DisplayName;
    public string Section => Employee.Department?.Name ?? "Ohne Abteilung";
    [ObservableProperty] private bool _isSelected;
}

public class ScenarioCard(ScenarioWeek week)
{
    public ScenarioWeek Week { get; } = week;
    public string Title => $"KW {WeekMath.IsoWeek(Week.Monday)} · {Week.Monday:dd.MM.} – {Week.Monday.AddDays(6):dd.MM.}";
    public string Lost => Week.LostHours == 0 ? "keine geplanten Dienste betroffen" : $"{Week.LostHours.ToString("0.#", CultureInfo.GetCultureInfo("de-DE"))} Std Ausfall";
    public string Verdict =>
        Week.NewIssues.Count == 0 ? "Keine neuen Lücken"
        : Week.IsCritical ? $"{Week.StillOpen.Count} Lücke(n) ohne Ersatz"
        : $"{Week.NewIssues.Count} Lücke(n), alle lassen sich ersetzen";
    public Brush Brush => Week.NewIssues.Count == 0 ? Palette.Ok : Week.IsCritical ? Palette.Error : Palette.Warn;
    public string Filled => Week.Filled == 0 ? "" : $"Automatisch lösbar: {Week.Filled} Dienst(e) durch andere Personen";
    public bool HasFilled => Week.Filled > 0;
    public IReadOnlyList<string> Open => Week.StillOpen;
    public bool HasOpen => Week.StillOpen.Count > 0;
    public IReadOnlyList<string> Issues => Week.NewIssues;
}

/// <summary>Was-wäre-wenn: Was passiert, wenn bestimmte Personen in einem Zeitraum ausfallen? Zeigt neue Lücken und ob sich andere finden.</summary>
public partial class ScenarioViewModel(WeekRepository weeks, BranchContext branch) : ObservableObject, IPage
{
    [ObservableProperty] private DateTime _from = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today)).AddDays(7).ToDateTime(TimeOnly.MinValue);
    [ObservableProperty] private DateTime _to = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today)).AddDays(20).ToDateTime(TimeOnly.MinValue);
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _isRunning;

    public ObservableCollection<PersonCheck> People { get; } = [];
    public ObservableCollection<ScenarioCard> Cards { get; } = [];

    public async Task OnShownAsync()
    {
        var keep = People.Where(p => p.IsSelected).Select(p => p.Employee.Id).ToHashSet();
        People.Clear();
        foreach (var e in await weeks.LoadEmployeesAsync(branch.Id))
            People.Add(new PersonCheck(e) { IsSelected = keep.Contains(e.Id) });
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        var selected = People.Where(p => p.IsSelected).Select(p => p.Employee.Id).ToHashSet();
        if (selected.Count == 0) { Message = "Bitte mindestens eine Person ankreuzen, die ausfällt."; return; }
        var from = DateOnly.FromDateTime(From);
        var to = DateOnly.FromDateTime(To);
        if (to < from) { Message = "„Bis“ liegt vor „Von“."; return; }
        if (to.DayNumber - from.DayNumber > 120) { Message = "Bitte höchstens etwa vier Monate auf einmal untersuchen."; return; }

        Message = "";
        IsRunning = true;
        try
        {
            var contexts = new List<WeekContext>();
            for (var m = WeekMath.MondayOf(from); m <= to; m = m.AddDays(7))
            {
                var d = await weeks.LoadAsync(branch.Id, m);
                contexts.Add(new WeekContext(m, branch.Config, d.Employees, d.Assignments, d.Extras, d.Before));
            }
            var result = await Task.Run(() => ScenarioAnalyzer.Run(contexts, selected, from, to));
            Cards.Clear();
            foreach (var w in result) Cards.Add(new ScenarioCard(w));

            var critical = result.Count(w => w.IsCritical);
            var withIssues = result.Count(w => w.NewIssues.Count > 0);
            var names = string.Join(", ", People.Where(p => selected.Contains(p.Employee.Id)).Select(p => p.Name).Take(3)) + (selected.Count > 3 ? " …" : "");
            Summary = critical > 0
                ? $"{names} fällt aus: in {critical} von {result.Count} Wochen bleiben Lücken ohne Ersatz."
                : withIssues > 0
                    ? $"{names} fällt aus: in {withIssues} Wochen entstehen Lücken, andere Personen können sie aber füllen."
                    : $"{names} fällt aus: keine neuen Lücken – der Plan trägt das.";
        }
        finally { IsRunning = false; }
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var p in People) p.IsSelected = false;
        Cards.Clear();
        Summary = "";
    }
}
