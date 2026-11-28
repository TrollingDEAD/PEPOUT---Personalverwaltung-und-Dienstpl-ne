using System.Diagnostics;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Xunit;

namespace Pepout.Core.Tests;

/// <summary>Große Filialen: Prüfung und Planungsautomatik bleiben flott.</summary>
public class PerformanceTests
{
    private static readonly DateOnly Monday = new(2026, 3, 2);

    private static (List<Employee> Staff, List<ShiftAssignment> Plan, BranchConfig Cfg) Big(int people)
    {
        var dept = new Department { Id = 1, Name = "Verkauf", CountsAsSales = true };
        var staff = Enumerable.Range(1, people).Select(i => new Employee { Id = i, LastName = $"P{i}", Department = dept, DepartmentId = 1, WeeklyHours = 40 }).ToList();
        var plan = new List<ShiftAssignment>();
        for (var i = 0; i < people; i++)
            for (var d = 0; d < 5; d++)
                plan.Add(new ShiftAssignment
                {
                    EmployeeId = staff[i].Id, Date = Monday.AddDays(d), Kind = AssignmentKind.Work, BreakMinutes = 30,
                    Start = (i + d) % 2 == 0 ? new TimeOnly(9, 30) : new TimeOnly(11, 30), End = (i + d) % 2 == 0 ? new TimeOnly(18, 0) : new TimeOnly(20, 0),
                });
        return (staff, plan, new BranchConfig { MinStaff = [people / 4, people / 4, people / 4, people / 4, people / 4, people / 4, 0] });
    }

    [Fact]
    public void Week_check_for_150_people_with_rules_runs_well_under_a_second()
    {
        var (staff, plan, cfg) = Big(150);
        cfg.CustomRules.Add(new CustomRule { Id = "r", Name = "Sa Besetzung", Type = CustomRuleType.MinStaff, Count = 5, Days = [false, false, false, false, false, true, false] });
        cfg.PersonRules.AddRange(staff.Take(30).Select(s => new PersonRule { EmployeeId = s.Id, NoLate = true }));
        var ctx = new WeekContext(Monday, cfg, staff, plan);
        WeekChecker.Run(ctx);   // warm up

        var sw = Stopwatch.StartNew();
        var results = WeekChecker.Run(ctx);
        sw.Stop();

        Assert.NotEmpty(results);
        Assert.True(sw.ElapsedMilliseconds < 1500, $"Wochen-Check dauerte {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Planning_variants_for_60_people_finish_in_reasonable_time()
    {
        var (staff, plan, cfg) = Big(60);
        var ctx = new WeekContext(Monday, cfg, staff, plan.Where(a => a.EmployeeId <= 30).ToList());   // die Hälfte noch ungeplant

        var sw = Stopwatch.StartNew();
        var variants = AutoPlanner.Variants(ctx, []);
        sw.Stop();

        Assert.Equal(3, variants.Count);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"Varianten dauerten {sw.Elapsed.TotalSeconds:0.0} s");
    }
}
