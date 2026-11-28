using Pepout.Core.Models;
using Pepout.Core.Planning;
using Xunit;

namespace Pepout.Core.Tests;

public class UpgradeFeatureTests
{
    private static readonly Department Sales = new() { Id = 1, Name = "Verkauf", CountsAsSales = true };
    private static readonly DateOnly Monday = new(2026, 3, 2);

    private static Employee Emp(int id, double rate = 0) => new() { Id = id, LastName = $"P{id}", Salutation = "Frau", Department = Sales, DepartmentId = 1, WeeklyHours = 40, HourlyRate = rate };

    private static ShiftAssignment Work(int emp, DateOnly date, string from, string to, int brk = 0) =>
        new() { EmployeeId = emp, Date = date, Kind = AssignmentKind.Work, Start = TimeOnly.Parse(from), End = TimeOnly.Parse(to), BreakMinutes = brk };

    private static BranchConfig Quiet() => new() { MinStaff = [0, 0, 0, 0, 0, 0, 0], CashSkill = "", CloseSkill = "", State = "SN" };

    // ---------------------------------------------------------------- Zuschläge und Kosten

    [Fact]
    public void Sunday_and_holiday_surcharges_cover_the_whole_shift()
    {
        var cfg = Quiet();
        cfg.Surcharges.Add(new SurchargeRule { Name = "Sonntag", Kind = SurchargeKind.Sunday, Percent = 50 });
        cfg.Surcharges.Add(new SurchargeRule { Name = "Feiertag", Kind = SurchargeKind.Holiday, Percent = 100 });
        var entry = new ShiftEntry(AssignmentKind.Work, new TimeOnly(10, 0), new TimeOnly(18, 30), 30);   // 8 h netto

        Assert.Equal(8.0, Surcharges.Split(entry, new DateOnly(2026, 3, 8), cfg)["Sonntag"], 3);          // Sonntag
        Assert.Equal(0.0, Surcharges.Split(entry, new DateOnly(2026, 3, 8), cfg)["Feiertag"], 3);
        Assert.Equal(8.0, Surcharges.Split(entry, new DateOnly(2026, 5, 1), cfg)["Feiertag"], 3);         // Tag der Arbeit
        Assert.Equal(0.0, Surcharges.Split(entry, new DateOnly(2026, 3, 3), cfg)["Sonntag"], 3);
    }

    [Fact]
    public void Time_window_surcharge_counts_only_the_hours_inside_the_window_and_handles_midnight()
    {
        var cfg = Quiet();
        cfg.Surcharges.Add(new SurchargeRule { Name = "Spät", Kind = SurchargeKind.TimeWindow, From = new(20, 0), To = new(23, 59), Percent = 25 });
        cfg.Surcharges.Add(new SurchargeRule { Name = "Nacht", Kind = SurchargeKind.TimeWindow, From = new(23, 0), To = new(6, 0), Percent = 40 });

        var evening = new ShiftEntry(AssignmentKind.Work, new TimeOnly(15, 0), new TimeOnly(22, 0), 0);   // 2 h nach 20 Uhr
        Assert.Equal(2.0, Surcharges.Split(evening, Monday, cfg)["Spät"], 3);

        var late = new ShiftEntry(AssignmentKind.Work, new TimeOnly(22, 0), new TimeOnly(2, 0), 0);       // über Mitternacht, 4 h
        var split = Surcharges.Split(late, Monday, cfg);
        Assert.Equal(2.0, split["Spät"], 3);     // 22–24
        Assert.Equal(3.0, split["Nacht"], 3);    // 23–02
    }

    [Fact]
    public void Break_is_deducted_proportionally()
    {
        var cfg = Quiet();
        cfg.Surcharges.Add(new SurchargeRule { Name = "Sonntag", Kind = SurchargeKind.Sunday, Percent = 50 });
        var entry = new ShiftEntry(AssignmentKind.Work, new TimeOnly(10, 0), new TimeOnly(19, 0), 60);    // 9 h brutto, 8 h netto

        Assert.Equal(8.0, Surcharges.Split(entry, new DateOnly(2026, 3, 8), cfg)["Sonntag"], 3);
    }

    [Fact]
    public void Pay_line_adds_base_cost_and_surcharge_cost()
    {
        var cfg = Quiet();
        cfg.Surcharges.Add(new SurchargeRule { Name = "Sonntag", Kind = SurchargeKind.Sunday, Percent = 50 });
        var emp = Emp(1, rate: 14);
        var sunday = new DateOnly(2026, 3, 8);

        var line = Assert.Single(Surcharges.Compute([emp], [Work(1, sunday, "10:00", "18:00")], cfg));

        Assert.Equal(8.0, line.Hours, 3);
        Assert.Equal(8 * 14.0, line.BaseCost, 3);
        Assert.Equal(8 * 14.0 * 0.5, line.SurchargeCost, 3);
    }

    [Fact]
    public void Earnings_show_limit_usage_and_projection_including_planned_days()
    {
        var cfg = Quiet();
        var emp = Emp(1, rate: 14);
        emp.MonthlyEarningsLimit = 600;
        var today = new DateOnly(2026, 3, 10);
        var assignments = Enumerable.Range(0, 20).Select(i => Work(1, new DateOnly(2026, 3, 1).AddDays(i), "10:00", "16:00")).ToList();   // 6 h × 14 € = 84 €/Tag

        var status = Assert.Single(Earnings.ForMonth([emp], assignments, cfg, today));

        Assert.Equal(10 * 84.0, status.Earned, 3);       // bis einschließlich 10.03.
        Assert.Equal(20 * 84.0, status.Projected, 3);
        Assert.True(status.Exceeded);
        Assert.True(status.ProjectedExceeded);
    }

    // ---------------------------------------------------------------- Verträge

    [Fact]
    public void Contract_with_validity_changes_target_hours_from_its_start_date()
    {
        var emp = Emp(1);
        var contracts = new[]
        {
            new EmployeeContract { EmployeeId = 1, ValidFrom = new DateOnly(2026, 1, 1), WeeklyHours = 30, VacationDays = 28 },
            new EmployeeContract { EmployeeId = 1, ValidFrom = new DateOnly(2026, 6, 1), WeeklyHours = 20, VacationDays = 28, HourlyRate = 15 },
        };

        Assert.Equal(40, ContractRules.At(emp, contracts, new DateOnly(2025, 12, 31)).WeeklyHours);   // vor dem ersten Eintrag: Stammdaten
        Assert.Equal(30, ContractRules.At(emp, contracts, new DateOnly(2026, 3, 1)).WeeklyHours);
        Assert.Equal(20, ContractRules.At(emp, contracts, new DateOnly(2026, 6, 1)).WeeklyHours);

        var copy = new[] { Emp(1) };
        ContractRules.Apply(copy, contracts, new DateOnly(2026, 7, 1));
        Assert.Equal(20, copy[0].WeeklyHours);
        Assert.Equal(15, copy[0].HourlyRate);
    }

    [Fact]
    public void Milestones_list_probation_and_contract_ends_in_the_coming_weeks()
    {
        var a = Emp(1); a.ProbationEnd = new DateOnly(2026, 3, 20);
        var b = Emp(2); b.ContractEnd = new DateOnly(2026, 9, 1);
        var today = new DateOnly(2026, 3, 1);

        var list = ContractRules.Milestones([a, b], today);

        var only = Assert.Single(list);
        Assert.Equal(1, only.Employee.Id);
    }

    // ---------------------------------------------------------------- neue Prüfungen

    [Fact]
    public void Late_followed_by_early_is_flagged_even_across_the_week_boundary()
    {
        var cfg = Quiet();
        var before = new[] { Work(1, Monday.AddDays(-1), "11:30", "20:00") };            // Sonntag davor Spät
        var week = new[] { Work(1, Monday, "09:30", "18:00") };                            // Montag Früh

        var result = WeekChecker.Run(new WeekContext(Monday, cfg, [Emp(1)], week, null, before)).Single(r => r.Key == "sequence");

        Assert.Equal(CheckSeverity.Warning, result.Severity);
        Assert.Single(result.Items);
    }

    [Fact]
    public void Expired_qualification_no_longer_counts_and_is_reported()
    {
        var cfg = Quiet();
        var skill = new Skill { Id = 5, Name = "Ersthelfer" };
        var extras = new WeekExtras([skill], new Dictionary<int, IReadOnlySet<int>>(), [], [], [new SkillExpiry(1, 5, Monday.AddDays(-10))]);

        var result = WeekChecker.Run(new WeekContext(Monday, cfg, [Emp(1)], [], extras)).Single(r => r.Key == "expiry");

        Assert.Equal(CheckSeverity.Warning, result.Severity);
        Assert.Contains("abgelaufen", result.Items[0].Text);
    }

    [Fact]
    public void Max_absent_rule_counts_vacation_sick_and_free_days()
    {
        var cfg = Quiet();
        cfg.CustomRules.Add(new CustomRule { Id = "ma", Name = "Höchstens 1 weg", Type = CustomRuleType.MaxAbsent, Count = 1, Days = [true, true, true, true, true, true, true] });
        var vac = new ShiftAssignment { EmployeeId = 1, Date = Monday, Kind = AssignmentKind.Vacation };
        var sick = new ShiftAssignment { EmployeeId = 2, Date = Monday, Kind = AssignmentKind.Sick };

        var result = WeekChecker.Run(new WeekContext(Monday, cfg, [Emp(1), Emp(2), Emp(3)], [vac, sick])).Single(r => r.Key == "rule:ma");

        Assert.Equal(CheckSeverity.Warning, result.Severity);
        Assert.Single(result.Items);
    }

    // ---------------------------------------------------------------- Varianten und Szenario

    [Fact]
    public void Auto_plan_variants_return_three_comparable_options_that_never_overwrite()
    {
        var cfg = Quiet();
        cfg.MinStaff = [2, 2, 2, 2, 2, 2, 0];
        var staff = Enumerable.Range(1, 6).Select(i => Emp(i)).ToList();
        var existing = Work(1, Monday, "09:30", "18:00");

        var variants = AutoPlanner.Variants(new WeekContext(Monday, cfg, staff, [existing]), []);

        Assert.Equal(3, variants.Count);
        Assert.All(variants, v =>
        {
            Assert.DoesNotContain(v.Result.Changes, c => c.EmployeeId == 1 && c.Date == Monday);
            Assert.NotNull(v.Metrics);
        });
        Assert.All(variants.SelectMany(v => v.Result.Changes).Where(c => !c.FromStandard), c => Assert.False(string.IsNullOrWhiteSpace(c.Why)));
    }

    [Fact]
    public void Scenario_reports_new_gaps_and_tries_to_fill_them()
    {
        var cfg = Quiet();
        cfg.MinStaff = [1, 1, 1, 1, 1, 1, 0];
        var staff = Enumerable.Range(1, 4).Select(i => Emp(i)).ToList();
        // Person 1 ist die einzige, die am Montag von 9:30 bis 20:00 arbeitet
        var plan = new[] { Work(1, Monday, "09:30", "18:00"), Work(2, Monday, "11:30", "20:00") };
        var week = new WeekContext(Monday, cfg, staff, plan);

        var result = Assert.Single(ScenarioAnalyzer.Run([week], new HashSet<int> { 1 }, Monday, Monday));

        Assert.True(result.LostHours > 0);
        Assert.NotEmpty(result.NewIssues);          // vormittags fehlt jetzt jemand
        Assert.True(result.Filled >= 1);            // Person 3 oder 4 kann einspringen
    }
}
