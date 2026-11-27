using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.Core.Tests;

public class HolidayCalendarTests
{
    [Fact]
    public void Easter_2026_IsApril5() => Assert.Equal(new DateOnly(2026, 4, 5), HolidayCalendar.Easter(2026));

    [Fact]
    public void Saxony2026_MatchesKnownList()
    {
        var h = HolidayCalendar.For(2026, "SN");
        Assert.Equal("Karfreitag", h[new DateOnly(2026, 4, 3)]);
        Assert.Equal("Christi Himmelfahrt", h[new DateOnly(2026, 5, 14)]);
        Assert.Equal("Pfingstmontag", h[new DateOnly(2026, 5, 25)]);
        Assert.Equal("Reformationstag", h[new DateOnly(2026, 10, 31)]);
        Assert.Equal("Buß- und Bettag", h[new DateOnly(2026, 11, 18)]);
        Assert.Equal(11, h.Count);
    }

    [Fact]
    public void StateDifferences()
    {
        Assert.DoesNotContain(new DateOnly(2026, 10, 31), HolidayCalendar.For(2026, "BY").Keys);
        Assert.Contains(new DateOnly(2026, 1, 6), HolidayCalendar.For(2026, "BY").Keys);
        Assert.Contains(new DateOnly(2026, 11, 1), HolidayCalendar.For(2026, "NW").Keys);
    }
}

public class VacationRulesTests
{
    private static readonly BranchConfig Cfg = new() { State = "SN", MaxVacationParallel = 2 };
    private static readonly Employee Emp = new() { Id = 1, LastName = "Muster", Salutation = "Frau", VacationDays = 30 };

    private static VacationRequest Req(string from, string to) =>
        new() { EmployeeId = 1, From = DateOnly.Parse(from), To = DateOnly.Parse(to) };

    [Fact]
    public void CountedDays_SkipSundaysAndHolidays()
    {
        // Mo 30.03. – Sa 11.04.2026: 12 Werktage, davon Karfreitag 03.04. und Ostermontag 06.04. frei = 10; der Sonntag zählt nie
        var days = VacationRules.CountedDays(new(2026, 3, 30), new(2026, 4, 11), Cfg);
        Assert.Equal(10, days.Count);
        Assert.DoesNotContain(new DateOnly(2026, 4, 3), days);
    }

    [Fact]
    public void Check_FindsBlocksAndLimitAndRest()
    {
        var blocks = new[] { new VacationBlock { Target = "ALLE", From = new(2026, 12, 21), To = new(2026, 12, 31), Reason = "Weihnachtsgeschäft" } };
        ShiftAssignment V(int emp, string d) => new() { EmployeeId = emp, Date = DateOnly.Parse(d), Kind = AssignmentKind.Vacation };
        var others = new[] { V(2, "2026-12-21"), V(3, "2026-12-21"), V(2, "2026-12-22") };

        var r = VacationRules.Check(Req("2026-12-21", "2026-12-23"), Emp, null, blocks, others, ownVacationDaysThisYear: 29, Cfg);

        Assert.Contains("Weihnachtsgeschäft", r.BlockMessage);
        Assert.Equal([new DateOnly(2026, 12, 21)], r.OverLimit);   // 2 andere + 1 > 2
        Assert.Equal(30 - 29 - 3, r.RestAfter);
        Assert.True(r.HasProblems);
    }

    [Fact]
    public void BlockTargets_MatchDepartmentOrPerson()
    {
        var onDept = new VacationBlock { Target = "Kasse" };
        var onPerson = new VacationBlock { Target = "Muster" };
        Assert.True(VacationRules.BlockApplies(onDept, Emp, "Kasse"));
        Assert.False(VacationRules.BlockApplies(onDept, Emp, "Lager"));
        Assert.True(VacationRules.BlockApplies(onPerson, Emp, "Lager"));
    }

    [Fact]
    public void CleanRequest_HasNoProblems()
    {
        var r = VacationRules.Check(Req("2026-06-02", "2026-06-05"), Emp, null, [], [], 0, Cfg);
        Assert.False(r.HasProblems);
        Assert.Equal(4, r.Days);
    }
}

public class WishRulesTests
{
    private static readonly BranchConfig Cfg = new();
    private static ShiftEntry Early => new(AssignmentKind.Work, new(9, 30), new(18, 0), 30);
    private static ShiftEntry Late => new(AssignmentKind.Work, new(11, 30), new(20, 0), 30);
    private static readonly DateOnly Monday = new(2026, 11, 23);

    [Fact]
    public void Unavailable_IsHard_WishFree_IsSoft()
    {
        var days = new[] { new WishDay { EmployeeId = 1, Weekday = 0, Kind = WishKind.Unavailable },
                           new WishDay { EmployeeId = 2, Weekday = 0, Kind = WishKind.Free } };
        Assert.NotNull(WishRules.Evaluate(1, Monday, Early, Cfg, days, []).Hard);
        var soft = WishRules.Evaluate(2, Monday, Early, Cfg, days, []);
        Assert.Null(soft.Hard);
        Assert.NotNull(soft.Soft);
    }

    [Fact]
    public void OnlyEarly_RejectsLateShift()
    {
        var days = new[] { new WishDay { EmployeeId = 1, Weekday = 0, Kind = WishKind.OnlyEarly } };
        Assert.Null(WishRules.Evaluate(1, Monday, Early, Cfg, days, []).Message);
        Assert.NotNull(WishRules.Evaluate(1, Monday, Late, Cfg, days, []).Hard);
    }

    [Fact]
    public void DateRange_TakesPrecedence_AndFreeDaysAreNeverViolations()
    {
        var dates = new[] { new WishDate { EmployeeId = 1, From = Monday, To = Monday.AddDays(2), Kind = WishDateKind.Unavailable } };
        Assert.NotNull(WishRules.Evaluate(1, Monday.AddDays(1), Early, Cfg, [], dates).Hard);
        Assert.Null(WishRules.Evaluate(1, Monday.AddDays(3), Early, Cfg, [], dates).Message);
        Assert.False(WishRules.Evaluate(1, Monday, new ShiftEntry(AssignmentKind.Free), Cfg, [], dates).Violated);
    }
}

public class SkillChecksAndReplacementTests
{
    private static readonly DateOnly Monday = new(2026, 11, 23);
    private static readonly Department Sales = new() { Id = 1, Name = "Verkauf", CountsAsSales = true };
    private static readonly Skill Cash = new() { Id = 10, Name = "Kasse", MinPresent = 1 };
    private static readonly Skill Close = new() { Id = 11, Name = "Kassenabschluss", MinPresent = 1 };
    private static readonly Skill Truck = new() { Id = 12, Name = "Führerschein", MinPresent = 1 };

    private static Employee Emp(int id, double soll = 40) => new()
        { Id = id, LastName = $"P{id}", Salutation = "Frau", WeeklyHours = soll, Department = Sales, DepartmentId = 1 };

    private static ShiftAssignment Work(int emp, int day, string from, string to) => new()
    {
        EmployeeId = emp, Date = Monday.AddDays(day), Kind = AssignmentKind.Work, Start = TimeOnly.Parse(from), End = TimeOnly.Parse(to), BreakMinutes = 30
    };

    private static WeekExtras Extras(params (int Emp, int Skill)[] has) => new(
        [Cash, Close, Truck],
        has.GroupBy(h => h.Emp).ToDictionary(g => g.Key, g => (IReadOnlySet<int>)g.Select(x => x.Skill).ToHashSet()),
        [], []);

    private static BranchConfig Cfg => new() { MinStaff = [1, 1, 1, 1, 1, 1, 0] };

    private static CheckResult Run(string key, IReadOnlyList<Employee> e, IReadOnlyList<ShiftAssignment> a, WeekExtras x) =>
        WeekChecker.Run(new WeekContext(Monday, Cfg, e, a, x)).Single(r => r.Key == key);

    [Fact]
    public void Cash_FlagsSlotsWithoutCashSkill_AndOffersGap()
    {
        // P1 hat Kasse und arbeitet 09:30–14:00; danach niemand mit Kasse
        var r = Run("cash", [Emp(1), Emp(2)], [Work(1, 0, "09:30", "14:00"), Work(2, 0, "09:30", "20:00")], Extras((1, 10)));
        var mo = r.Items.Single(i => i.Date == Monday);
        Assert.Equal(new TimeOnly(14, 0), mo.Gap!.From);
        Assert.Equal("Kasse", mo.Gap.Skill);
        Assert.Equal(CheckSeverity.Error, r.Severity);
    }

    [Fact]
    public void Close_RequiresSkillHolderUntilClosing()
    {
        var emps = new[] { Emp(1), Emp(2) };
        var open = Run("close", emps, [Work(1, 0, "09:30", "18:00"), Work(2, 0, "11:30", "20:00")], Extras((1, 11)));
        Assert.Contains(open.Items, i => i.Date == Monday);   // P1 kann abschließen, geht aber um 18:00

        var ok = Run("close", emps, [Work(2, 0, "11:30", "20:00")], Extras((2, 11)));
        Assert.DoesNotContain(ok.Items, i => i.Date == Monday);
    }

    [Fact]
    public void Skills_ChecksMinimumPerSalesDay()
    {
        var r = Run("skills", [Emp(1)], [Work(1, 0, "09:30", "18:00")], Extras());
        Assert.Contains(r.Items, i => i.Text.Contains("Führerschein") && i.Date == Monday);
        Assert.DoesNotContain(r.Items, i => i.Text.Contains("„Kasse“"));   // Kasse hat eine eigene Prüfung
    }

    [Fact]
    public void Replacement_RanksByOpenHours_AndRespectsRestAndStatus()
    {
        var emps = new[] { Emp(1), Emp(2), Emp(3), Emp(4), Emp(5, soll: 0) };
        var assignments = new List<ShiftAssignment>
        {
            Work(1, 0, "09:30", "18:00"),                                             // arbeitet bereits
            new() { EmployeeId = 2, Date = Monday, Kind = AssignmentKind.Vacation },    // Urlaub
            Work(3, 6 - 1, "11:30", "20:00"),                                          // Sa Spät -> Mo kein Problem
            new() { EmployeeId = 4, Date = Monday, Kind = AssignmentKind.Free },
        };
        // P4 hat in der Woche schon 40 h (5 Tage) -> kaum Reserve
        for (var d = 1; d <= 4; d++) assignments.Add(Work(4, d, "09:30", "18:00"));
        assignments.Add(Work(4, 5, "09:30", "18:00"));

        var result = ReplacementFinder.Find(new Gap(Monday, new(11, 30), new(20, 0)), new WeekContext(Monday, Cfg, emps, assignments));

        var ids = result.Select(c => c.Employee.Id).ToList();
        Assert.DoesNotContain(1, ids);   // arbeitet schon
        Assert.DoesNotContain(2, ids);   // Urlaub
        Assert.Contains(3, ids);
        Assert.Contains(5, ids);         // Aushilfe
        Assert.True(ids.IndexOf(3) < ids.IndexOf(4));   // P3 hat mehr Luft zum Soll als P4
    }

    [Fact]
    public void Replacement_RejectsRestTimeViolation_AndMissingSkill()
    {
        var emps = new[] { Emp(1), Emp(2) };
        var assignments = new[] { Work(1, 0, "11:30", "20:00") };   // Mo spät
        // Gap Di 09:30: nur 13,5 h Ruhe -> ok; Gap Di 06:30 wäre zu kurz
        var ok = ReplacementFinder.Find(new Gap(Monday.AddDays(1), new(9, 30), new(14, 0)), new WeekContext(Monday, Cfg, emps, assignments));
        Assert.Contains(ok, c => c.Employee.Id == 1);
        var tooEarly = ReplacementFinder.Find(new Gap(Monday.AddDays(1), new(6, 30), new(10, 0)), new WeekContext(Monday, Cfg, emps, assignments));
        Assert.DoesNotContain(tooEarly, c => c.Employee.Id == 1);

        var skilled = ReplacementFinder.Find(new Gap(Monday.AddDays(1), new(9, 30), new(14, 0), "Kasse"),
            new WeekContext(Monday, Cfg, emps, assignments, Extras((2, 10))));
        Assert.Equal([2], skilled.Select(c => c.Employee.Id).ToArray());
    }

    [Fact]
    public void Replacement_ExcludesFailingPerson_ForAbsenceScenario()
    {
        var emps = new[] { Emp(1), Emp(2) };
        var result = ReplacementFinder.Find(new Gap(Monday, new(9, 30), new(14, 0)), new WeekContext(Monday, Cfg, emps, []), excludeEmployeeId: 1);
        Assert.Equal([2], result.Select(c => c.Employee.Id).ToArray());
    }
}

public class EvaluationTests
{
    private static readonly BranchConfig Cfg = new() { AccountWarn = 10, AccountAlert = 20 };

    private static Employee Emp(int id, double soll = 40, double carry = 0) => new()
        { Id = id, LastName = $"P{id}", WeeklyHours = soll, CarryHours = carry, Department = new Department { CountsAsSales = true } };

    private static IEnumerable<ShiftAssignment> Week(int emp, DateOnly monday, int days, string from = "09:30", string to = "18:00") =>
        Enumerable.Range(0, days).Select(d => new ShiftAssignment
        {
            EmployeeId = emp, Date = monday.AddDays(d), Kind = AssignmentKind.Work,
            Start = TimeOnly.Parse(from), End = TimeOnly.Parse(to), BreakMinutes = 30
        });

    [Fact]
    public void Account_SumsPlannedWeeksOnly_WithCarry()
    {
        var m1 = new DateOnly(2026, 11, 2);
        var data = Week(1, m1, 6).Concat(Week(1, m1.AddDays(7), 5));   // 48 h und 40 h bei Soll 40
        var row = HourAccounts.Compute([Emp(1, carry: 1)], data, new DateOnly(2026, 11, 12), Cfg).Single();
        Assert.Equal(2, row.WeeksPlanned);
        Assert.Equal(1 + 8, row.Balance);
        Assert.Equal(AccountLevel.Ok, row.Level);
    }

    [Fact]
    public void Account_Levels_AndAdvice()
    {
        var m = new DateOnly(2026, 11, 2);
        var data = Enumerable.Range(0, 3).SelectMany(w => Week(1, m.AddDays(7 * w), 6));   // +24 h
        var rows = HourAccounts.Compute([Emp(1)], data, new DateOnly(2026, 11, 20), Cfg);
        Assert.Equal(AccountLevel.Alert, rows[0].Level);

        var advice = HourAccounts.Advice(rows, new DateOnly(2026, 11, 20), Cfg).Single();
        Assert.True(advice.PerWeek > 0);
        Assert.Contains("weniger", advice.Text);
        Assert.Equal(6, advice.WeeksLeft);   // 20.11. bis 31.12.
    }

    [Fact]
    public void Fairness_CountsShiftClassesAndSundays()
    {
        var monday = new DateOnly(2026, 11, 23);
        var data = Week(1, monday, 5, "09:30", "18:00")
            .Concat(Week(2, monday, 4, "11:30", "20:00"))
            .Append(new ShiftAssignment { EmployeeId = 2, Date = new DateOnly(2026, 11, 29), Kind = AssignmentKind.Work, Start = new(11, 30), End = new(20, 0), BreakMinutes = 30 })
            .ToList();
        var rows = Fairness.Compute([Emp(1), Emp(2)], data, new BranchConfig(), monday, monday.AddDays(6), new DateOnly(2026, 11, 27));

        Assert.Equal(5, rows[0].Early);
        Assert.Equal(5, rows[1].Late);
        Assert.Equal(1, rows[1].Sundays);
        Assert.False(rows[0].SundaysAtRisk);
        Assert.True(rows[0].FreeSundays >= 46);
    }

    [Fact]
    public void Demand_ComparesRequirementToContractHours()
    {
        var emps = new[] { Emp(1), Emp(2, soll: 20) };
        var cfg = new BranchConfig { MinStaff = [2, 2, 2, 2, 2, 2, 0], OpenFrom = new(9, 30), OpenTo = new(20, 0) };
        var d = Demand.Compute(new DateOnly(2026, 11, 23), [], emps, cfg);

        Assert.Equal(2 * 21 * 0.5 * 6, d.RequiredWeek);   // 21 Halbstunden, 2 Personen, 6 Tage
        Assert.Equal(60, d.ContractHours);
        Assert.Equal(d.RequiredWeek - 60, d.Gap);
    }
}
