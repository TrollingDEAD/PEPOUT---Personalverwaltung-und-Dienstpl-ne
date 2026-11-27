using Pepout.Core.Models;
using Pepout.Core.Planning;
using Xunit;

namespace Pepout.Core.Tests;

public class RuleSystemTests
{
    private static readonly DateOnly Monday = new(2026, 3, 2);   // ein Montag, kein Feiertag in der Woche
    private static readonly Department Sales = new() { Id = 1, Name = "Verkauf", CountsAsSales = true };

    private static Employee Emp(int id, double hours = 40, bool trainee = false) =>
        new() { Id = id, LastName = $"P{id}", Salutation = "Frau", WeeklyHours = hours, Department = Sales, DepartmentId = 1, IsTrainee = trainee };

    private static ShiftAssignment Work(int emp, DateOnly date, string from = "09:30", string to = "18:00") =>
        new() { EmployeeId = emp, Date = date, Kind = AssignmentKind.Work, Start = TimeOnly.Parse(from), End = TimeOnly.Parse(to), BreakMinutes = 30 };

    private static BranchConfig Quiet() => new()
    {
        MinStaff = [0, 0, 0, 0, 0, 0, 0], CashSkill = "", CloseSkill = "", MaxConsecutiveDays = 6, State = "SN",
    };

    private static WeekContext Ctx(BranchConfig cfg, IEnumerable<Employee> emps, IEnumerable<ShiftAssignment> work,
        IEnumerable<ShiftAssignment>? before = null, WeekExtras? extras = null) =>
        new(Monday, cfg, [.. emps], [.. work], extras, before is null ? null : [.. before]);

    private static CheckResult Get(IEnumerable<CheckResult> r, string key) => r.Single(x => x.Key == key);

    [Fact]
    public void Consecutive_days_count_across_the_week_boundary()
    {
        var before = Enumerable.Range(1, 5).Select(i => Work(1, Monday.AddDays(-i)));   // Mo..Fr der Vorwoche und Sa/So davor: 5 Tage
        var thisWeek = new[] { Work(1, Monday), Work(1, Monday.AddDays(1)) };           // → 6. und 7. Tag in Folge

        var r = Get(WeekChecker.Run(Ctx(Quiet(), [Emp(1)], thisWeek, before)), "consecutive");

        Assert.Equal(CheckSeverity.Warning, r.Severity);
        Assert.Single(r.Items);
        Assert.Equal(Monday.AddDays(1), r.Items[0].Date);
    }

    [Fact]
    public void Person_limit_overrides_the_branch_default()
    {
        var cfg = Quiet();
        cfg.PersonRules.Add(new PersonRule { EmployeeId = 1, MaxConsecutiveDays = 2 });
        var week = Enumerable.Range(0, 3).Select(i => Work(1, Monday.AddDays(i)));

        Assert.Single(Get(WeekChecker.Run(Ctx(cfg, [Emp(1)], week)), "consecutive").Items);
    }

    [Fact]
    public void Fixed_free_day_is_an_error()
    {
        var cfg = Quiet();
        var rule = new PersonRule { EmployeeId = 1 };
        rule.FreeDays[2] = true;   // Mittwoch
        cfg.PersonRules.Add(rule);

        var ok = Get(WeekChecker.Run(Ctx(cfg, [Emp(1)], [Work(1, Monday)])), "person");
        var bad = Get(WeekChecker.Run(Ctx(cfg, [Emp(1)], [Work(1, Monday.AddDays(2))])), "person");

        Assert.Equal(CheckSeverity.Ok, ok.Severity);
        Assert.Equal(CheckSeverity.Error, bad.Severity);
    }

    [Fact]
    public void No_late_rule_flags_a_late_shift()
    {
        var cfg = Quiet();
        cfg.PersonRules.Add(new PersonRule { EmployeeId = 1, NoLate = true });

        var r = Get(WeekChecker.Run(Ctx(cfg, [Emp(1)], [Work(1, Monday, "12:00", "20:00")])), "person");

        Assert.Equal(CheckSeverity.Error, r.Severity);
    }

    [Fact]
    public void Disabling_a_check_removes_it_and_severity_can_be_overridden()
    {
        var cfg = Quiet();
        cfg.CheckSettings["empty"] = new CheckSetting { Enabled = false };
        cfg.CheckSettings["consecutive"] = new CheckSetting { Strict = true };
        var before = Enumerable.Range(1, 6).Select(i => Work(1, Monday.AddDays(-i)));

        var results = WeekChecker.Run(Ctx(cfg, [Emp(1), Emp(2)], [Work(1, Monday)], before));

        Assert.DoesNotContain(results, x => x.Key == "empty");
        Assert.Equal(CheckSeverity.Error, Get(results, "consecutive").Severity);
    }

    [Fact]
    public void Custom_skill_rule_reports_a_gap_with_the_skill()
    {
        var cfg = Quiet();
        cfg.CustomRules.Add(new CustomRule
        {
            Id = "r1", Name = "Samstag Kasse", Type = CustomRuleType.MinSkill, Skill = "Kasse", Count = 1,
            Days = [false, false, false, false, false, true, false], From = new(10, 0), To = new(14, 0),
        });
        var skill = new Skill { Id = 7, Name = "Kasse" };
        var skills = new Dictionary<int, IReadOnlySet<int>> { [1] = new HashSet<int> { 7 } };
        var extras = new WeekExtras([skill], skills, [], []);
        var saturday = Monday.AddDays(5);

        var covered = Get(WeekChecker.Run(Ctx(cfg, [Emp(1), Emp(2)], [Work(1, saturday, "09:30", "15:00")], extras: extras)), "rule:r1");
        var uncovered = Get(WeekChecker.Run(Ctx(cfg, [Emp(1), Emp(2)], [Work(2, saturday, "09:30", "15:00")], extras: extras)), "rule:r1");

        Assert.Equal(CheckSeverity.Ok, covered.Severity);
        Assert.Equal(CheckSeverity.Warning, uncovered.Severity);
        var gap = Assert.Single(uncovered.Items).Gap!;
        Assert.Equal("Kasse", gap.Skill);
        Assert.Equal(new TimeOnly(10, 0), gap.From);
        Assert.Equal(new TimeOnly(14, 0), gap.To);
    }

    [Fact]
    public void Trainee_alone_is_flagged_only_without_a_colleague()
    {
        var cfg = Quiet();
        cfg.MinStaff = [1, 1, 1, 1, 1, 1, 0];
        var emps = new[] { Emp(1, trainee: true), Emp(2) };

        var alone = Get(WeekChecker.Run(Ctx(cfg, emps, [Work(1, Monday, "09:30", "18:00")])), "trainee");
        var together = Get(WeekChecker.Run(Ctx(cfg, emps, [Work(1, Monday, "09:30", "18:00"), Work(2, Monday, "09:30", "18:00")])), "trainee");

        Assert.NotEqual(CheckSeverity.Ok, alone.Severity);
        Assert.Equal(CheckSeverity.Ok, together.Severity);
    }

    [Fact]
    public void Replacement_finder_skips_people_whose_rules_forbid_the_shift()
    {
        var cfg = Quiet();
        var rule = new PersonRule { EmployeeId = 1 };
        rule.FreeDays[0] = true;
        cfg.PersonRules.Add(rule);
        var ctx = Ctx(cfg, [Emp(1), Emp(2)], []);

        var found = ReplacementFinder.Find(new Gap(Monday, new(9, 30), new(18, 0)), ctx);

        Assert.DoesNotContain(found, c => c.Employee.Id == 1);
        Assert.Contains(found, c => c.Employee.Id == 2);
    }

    [Fact]
    public void Auto_planner_uses_standard_week_but_respects_person_rules()
    {
        var cfg = Quiet();
        var rule = new PersonRule { EmployeeId = 1 };
        rule.FreeDays[0] = true;
        cfg.PersonRules.Add(rule);
        var shift = new ShiftEntry(AssignmentKind.Work, new TimeOnly(9, 30), new TimeOnly(18, 0), 30);
        var standard = new[] { (1, 0, shift), (1, 1, shift), (2, 0, shift) };

        var result = AutoPlanner.Fill(Ctx(cfg, [Emp(1), Emp(2)], []), standard);

        Assert.Equal(2, result.FromStandard);
        Assert.Single(result.Skipped);
        Assert.DoesNotContain(result.Changes, c => c.EmployeeId == 1 && c.Date == Monday);
    }

    [Fact]
    public void Auto_planner_closes_staffing_gaps_and_never_overwrites()
    {
        var cfg = Quiet();
        cfg.MinStaff = [1, 0, 0, 0, 0, 0, 0];
        var existing = Work(1, Monday, "09:30", "14:00");
        var ctx = Ctx(cfg, [Emp(1), Emp(2)], [existing]);

        var result = AutoPlanner.Fill(ctx, []);

        Assert.True(result.FromGaps >= 1);
        Assert.DoesNotContain(result.Changes, c => c.EmployeeId == 1 && c.Date == Monday);
        Assert.Empty(result.Open);
    }
}
