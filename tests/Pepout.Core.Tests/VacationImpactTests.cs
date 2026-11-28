using Pepout.Core.Models;
using Pepout.Core.Planning;
using Xunit;

namespace Pepout.Core.Tests;

public class VacationImpactTests
{
    private static readonly Department Sales = new() { Id = 1, Name = "Verkauf", CountsAsSales = true };
    private static readonly DateOnly Monday = new(2026, 3, 2);

    private static Employee Emp(int id) => new() { Id = id, LastName = $"P{id}", Department = Sales, DepartmentId = 1, WeeklyHours = 40 };

    private static BranchConfig Cfg(int min) => new()
    {
        MinStaff = [min, min, min, min, min, min, 0], SalesDays = [true, true, true, true, true, true, false], CashSkill = "Kasse", CloseSkill = "",
    };

    private static WeekExtras Extras(params int[] cashHolders)
    {
        var skill = new Skill { Id = 5, Name = "Kasse" };
        var map = cashHolders.ToDictionary(id => id, _ => (IReadOnlySet<int>)new HashSet<int> { 5 });
        return new WeekExtras([skill], map, [], []);
    }

    [Fact]
    public void Enough_staff_and_cash_holders_is_clear()
    {
        var staff = Enumerable.Range(1, 10).Select(Emp).ToList();
        var impact = VacationImpactAnalyzer.Analyze([Monday], staff[0], staff, [], Extras(2, 3, 4), Cfg(2));

        Assert.True(impact.IsClear);
    }

    [Fact]
    public void Too_few_staff_is_an_error()
    {
        var staff = Enumerable.Range(1, 3).Select(Emp).ToList();
        var impact = VacationImpactAnalyzer.Analyze([Monday], staff[0], staff, [], Extras(2, 3), Cfg(3));

        Assert.True(impact.HasErrors);
        Assert.Contains(impact.Issues, i => i.Text.Contains("Verkaufskräfte"));
    }

    [Fact]
    public void Last_cash_holder_on_vacation_is_an_error_and_single_one_a_warning()
    {
        var staff = Enumerable.Range(1, 8).Select(Emp).ToList();

        var none = VacationImpactAnalyzer.Analyze([Monday], staff[1], staff, [], Extras(2), Cfg(1));
        var one = VacationImpactAnalyzer.Analyze([Monday], staff[0], staff, [], Extras(1, 2), Cfg(1));

        Assert.Contains(none.Issues, i => i.Severity == CheckSeverity.Error && i.Text.Contains("Kasse"));
        Assert.Contains(one.Issues, i => i.Severity == CheckSeverity.Warning && i.Text.Contains("Kasse"));
    }

    [Fact]
    public void Others_on_vacation_or_sick_reduce_availability()
    {
        var staff = Enumerable.Range(1, 6).Select(Emp).ToList();
        var absent = new[]
        {
            new ShiftAssignment { EmployeeId = 2, Date = Monday, Kind = AssignmentKind.Vacation },
            new ShiftAssignment { EmployeeId = 3, Date = Monday, Kind = AssignmentKind.Sick },
        };

        var impact = VacationImpactAnalyzer.Analyze([Monday], staff[0], staff, absent, Extras(4, 5), Cfg(3));

        // verfügbar sind nur 4, 5 und 6: das Minimum 3 reicht, für Früh und Spät (2 × 3) aber nicht
        Assert.False(impact.HasErrors);
        Assert.True(impact.HasWarnings);
    }

    [Fact]
    public void Same_message_on_consecutive_days_is_grouped()
    {
        var staff = Enumerable.Range(1, 3).Select(Emp).ToList();
        var days = Enumerable.Range(0, 4).Select(i => Monday.AddDays(i)).ToList();

        var impact = VacationImpactAnalyzer.Analyze(days, staff[0], staff, [], Extras(2, 3), Cfg(3));

        Assert.True(impact.Lines.Count < impact.Issues.Count);
    }

    [Fact]
    public void Alternatives_prefer_better_scores_and_skip_the_past()
    {
        var from = new DateOnly(2026, 8, 3);
        var to = new DateOnly(2026, 8, 7);

        var alts = VacationImpactAnalyzer.Alternatives(from, to, (f, _) => f == from.AddDays(14) ? 0 : 5, currentScore: 10, today: new DateOnly(2026, 1, 1));

        Assert.Equal(from.AddDays(14), alts[0].From);
        Assert.DoesNotContain(alts, a => a.From <= new DateOnly(2026, 1, 1));
    }
}
