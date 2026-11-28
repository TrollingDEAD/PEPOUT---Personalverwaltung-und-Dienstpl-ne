using Pepout.Core.Models;
using Pepout.Core.Planning;
using Xunit;

namespace Pepout.Core.Tests;

public class WeekReportTests
{
    [Fact]
    public void Report_lists_absences_and_hour_deviations()
    {
        var monday = new DateOnly(2026, 3, 2);
        var ida = new Employee { Id = 1, FirstName = "Ida", LastName = "Probe", WeeklyHours = 40 };
        var ben = new Employee { Id = 2, FirstName = "Ben", LastName = "Muster", WeeklyHours = 0 };
        var plan = new List<ShiftAssignment>
        {
            new() { EmployeeId = 1, Date = monday, Kind = AssignmentKind.Sick },
            new() { EmployeeId = 1, Date = monday.AddDays(1), Kind = AssignmentKind.Sick },
            new() { EmployeeId = 2, Date = monday, Kind = AssignmentKind.Vacation },
        };

        var report = WeekReport.Build(new WeekContext(monday, new BranchConfig(), [ida, ben], plan), "Testfiliale");

        Assert.Equal("Wochenbericht KW 10", report.Title);
        Assert.Contains("Testfiliale", report.Subtitle);
        var away = report.Sections.Single(s => s.Title.StartsWith("Abwesenheiten"));
        Assert.Contains(away.Lines, l => l == "Probe: Krank (Mo, Di)");
        Assert.Contains(report.Sections, s => s.Title.StartsWith("Stunden") && s.Lines.Any(l => l.Contains("-")));   // Ida: 0 von 40 Std
    }

    [Fact]
    public void Report_shows_changes_since_publication()
    {
        var monday = new DateOnly(2026, 3, 2);
        var report = WeekReport.Build(new WeekContext(monday, new BranchConfig(), [], []), "F", ["Probe, Mo 02.03.: 9:30-18:00 → leer"], "Stand 1");
        var s = report.Sections.Single(x => x.Title.StartsWith("Änderungen seit dem Aushang: 1"));
        Assert.Equal(CheckSeverity.Warning, s.Severity);
        Assert.Contains(s.Lines, l => l.Contains("→ leer"));
    }
}
