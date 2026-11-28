using Pepout.Core.Models;

namespace Pepout.Core.Planning;

/// <summary>Auswirkung eines Ausfalls auf eine Woche.</summary>
/// <param name="NewIssues">Neue Lücken und Regelverstöße gegenüber dem bisherigen Plan.</param>
/// <param name="LostHours">Geplante Arbeitsstunden der Ausfälle.</param>
/// <param name="Filled">So viele Lücken lassen sich automatisch mit den übrigen Personen schließen.</param>
/// <param name="StillOpen">Lücken, die niemand mehr füllen kann.</param>
public record ScenarioWeek(DateOnly Monday, IReadOnlyList<string> NewIssues, double LostHours, int Filled, IReadOnlyList<string> StillOpen)
{
    public bool IsCritical => StillOpen.Count > 0;
}

public static class ScenarioAnalyzer
{
    private static bool Relevant(string key) => key is "staffing" or "cash" or "close" or "skills" or "trainee" || key.StartsWith("rule:", StringComparison.Ordinal);

    /// <summary>Was passiert, wenn die Personen im Zeitraum ausfallen? Prüft jede Woche gegen den bisherigen Plan und versucht, die Lücken automatisch zu schließen.</summary>
    public static IReadOnlyList<ScenarioWeek> Run(IEnumerable<WeekContext> weeks, IReadOnlySet<int> absent, DateOnly from, DateOnly to)
    {
        var result = new List<ScenarioWeek>();
        foreach (var week in weeks)
        {
            var baseline = WeekChecker.Run(week).Where(r => Relevant(r.Key)).SelectMany(r => r.Items.Select(i => $"{r.Title}: {i.Text}")).ToHashSet();

            double lost = 0;
            var assignments = new List<ShiftAssignment>();
            foreach (var a in week.Assignments)
            {
                if (absent.Contains(a.EmployeeId) && a.Date >= from && a.Date <= to)
                {
                    if (a.IsWork) lost += a.ToEntry().NetHours;
                    continue;   // ersetzt durch Ausfall unten
                }
                assignments.Add(a);
            }
            for (var d = 0; d < 7; d++)
            {
                var date = week.Monday.AddDays(d);
                if (date < from || date > to) continue;
                foreach (var id in absent.Where(id => week.Employees.Any(e => e.Id == id)))
                    assignments.Add(new ShiftAssignment { EmployeeId = id, Date = date, Kind = AssignmentKind.Sick });
            }

            var scenario = week with { Assignments = assignments };
            var issues = WeekChecker.Run(scenario).Where(r => Relevant(r.Key) && r.Severity != CheckSeverity.Ok)
                .SelectMany(r => r.Items.Select(i => $"{r.Title}: {i.Text}")).Where(t => !baseline.Contains(t)).ToList();

            var auto = AutoPlanner.Fill(scenario, [], strategy: AutoStrategy.Balanced);
            var stillOpen = auto.Open.Where(t => !baseline.Contains(t)).ToList();
            result.Add(new ScenarioWeek(week.Monday, issues, Math.Round(lost, 1), auto.FromGaps, stillOpen));
        }
        return result;
    }
}
