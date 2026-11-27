using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.Core.Tests;

public class WeekCheckerTests
{
    private static readonly DateOnly Monday = new(2026, 11, 23);
    private static readonly Department Sales = new() { Id = 1, Name = "Verkauf", CountsAsSales = true };
    private static readonly Department Office = new() { Id = 2, Name = "Büro", CountsAsSales = false };

    private static Employee Emp(int id, double soll = 40, Department? dept = null) => new()
    {
        Id = id, LastName = $"Test{id}", Salutation = "Frau", WeeklyHours = soll, Department = dept ?? Sales, DepartmentId = (dept ?? Sales).Id
    };

    private static ShiftAssignment Work(int emp, int day, string from, string to, int brk = 30) => new()
    {
        EmployeeId = emp, Date = Monday.AddDays(day), Kind = AssignmentKind.Work,
        Start = TimeOnly.Parse(from), End = TimeOnly.Parse(to), BreakMinutes = brk
    };

    private static BranchConfig Config(int min = 2) => new() { MinStaff = [min, min, min, min, min, min, 0] };

    private static CheckResult Run(string key, IReadOnlyList<Employee> emps, IReadOnlyList<ShiftAssignment> a, BranchConfig? c = null) =>
        WeekChecker.Run(new WeekContext(Monday, c ?? Config(), emps, a)).Single(r => r.Key == key);

    [Fact]
    public void SlotCoverage_CountsPresenceOnlyForSalesDepartments()
    {
        var emps = new Dictionary<int, Employee> { [1] = Emp(1), [2] = Emp(2, dept: Office) };
        var counts = SlotCoverage.Count(Monday, [Work(1, 0, "09:30", "11:00"), Work(2, 0, "09:30", "18:00")], emps, new BranchConfig());
        // 09:30, 10:00, 10:30 anwesend; 11:00 nicht mehr; Büro zählt nicht
        Assert.Equal([1, 1, 1, 0], counts[0].Take(4));
    }

    [Fact]
    public void Staffing_ReportsRangesBelowMinimum()
    {
        var result = Run("staffing", [Emp(1), Emp(2)],
            [Work(1, 0, "09:30", "18:00"), Work(2, 0, "11:30", "20:00")]);   // Mo: 09:30–11:30 nur 1 von 2

        Assert.Equal(CheckSeverity.Error, result.Severity);
        Assert.Contains(result.Items, i => i.Date == Monday && i.Text.Contains("09:30–11:30: nur 1 von 2"));
        Assert.True(result.Count >= 4);   // mindestens 4 Halbstunden am Montag; weitere Tage ohne Besetzung
    }

    [Fact]
    public void Staffing_IgnoresClosedDays()
    {
        var result = Run("staffing", [Emp(1)], [], new BranchConfig { MinStaff = [0, 0, 0, 0, 0, 0, 0] });
        Assert.Equal(CheckSeverity.Ok, result.Severity);
    }

    [Fact]
    public void Breaks_FlagsTooShortBreak()
    {
        var result = Run("breaks", [Emp(1)], [Work(1, 1, "09:30", "18:00", brk: 0)]);
        Assert.Single(result.Items);
        Assert.Contains("0 statt 30", result.Items[0].Text);
    }

    [Fact]
    public void Vacation_FlagsMoreThanAllowedInParallel()
    {
        ShiftAssignment V(int e) => new() { EmployeeId = e, Date = Monday, Kind = AssignmentKind.Vacation };
        var result = Run("vacation", [Emp(1), Emp(2), Emp(3)], [V(1), V(2), V(3)], new BranchConfig { MaxVacationParallel = 2 });
        Assert.Single(result.Items);
        Assert.Equal(Monday, result.Items[0].Date);
    }

    [Fact]
    public void Target_FlagsDeviationButNotAushilfen()
    {
        var emps = new[] { Emp(1), Emp(2, soll: 0) };
        var result = Run("target", emps, [Work(1, 0, "09:30", "18:00"), Work(2, 0, "09:30", "18:00")]);
        Assert.Single(result.Items);              // Person 1: 8 h statt 40
        Assert.Equal(1, result.Items[0].EmployeeId);
    }

    [Fact]
    public void NoEntry_ListsPeopleWithoutAnyEntry()
    {
        var result = Run("empty", [Emp(1), Emp(2)], [Work(1, 0, "09:30", "18:00")]);
        Assert.Equal(2, result.Items.Single().EmployeeId);
    }

    [Theory]
    [InlineData("09:30", "18:00", ShiftClass.Early)]
    [InlineData("11:30", "20:00", ShiftClass.Late)]
    [InlineData("10:30", "18:00", ShiftClass.Mid)]
    public void Classifier_UsesBranchLimits(string from, string to, ShiftClass expected) =>
        Assert.Equal(expected, ShiftClassifier.Classify(
            new ShiftEntry(AssignmentKind.Work, TimeOnly.Parse(from), TimeOnly.Parse(to), 30), new BranchConfig()));

    [Fact]
    public void Coverage_CountsThroughShiftInEarlyAndLate_EvenInNonSalesDepartment()
    {
        var emps = new Dictionary<int, Employee> { [1] = Emp(1, dept: Office), [2] = Emp(2) };
        var through = new ShiftAssignment { EmployeeId = 1, Date = Monday, Kind = AssignmentKind.Through,
            Start = new(9, 30), End = new(20, 0), BreakMinutes = 45 };
        var early = Work(2, 0, "09:30", "18:00");

        var c = CoverageCalculator.For(Monday, [through, early], emps, new BranchConfig());
        Assert.Equal(new Coverage(2, 0, 1), c);
    }

    [Fact]
    public void LongShiftWithBreak_IsWithinTenHoursNet()
    {
        // 09:30–20:00 mit 45 Min Pause = 9,75 h Arbeitszeit -> kein Verstoß
        var through = new ShiftAssignment { EmployeeId = 1, Date = Monday, Kind = AssignmentKind.Through,
            Start = new(9, 30), End = new(20, 0), BreakMinutes = 45 };
        Assert.Empty(Run("law", [Emp(1)], [through]).Items);
        // ohne Pause: 10,5 h -> Verstoß
        through.BreakMinutes = 0;
        Assert.Single(Run("law", [Emp(1)], [through]).Items);
    }

    [Fact]
    public void Config_RoundTripsAndToleratesGarbage()
    {
        var c = new BranchConfig { MaxVacationParallel = 5, MinStaff = [1, 2, 3, 4, 5, 6, 7] };
        var back = BranchConfig.FromJson(c.ToJson());
        Assert.Equal(5, back.MaxVacationParallel);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], back.MinStaff);
        Assert.Equal(2, BranchConfig.FromJson("{kaputt").MaxVacationParallel);
        Assert.Equal(7, BranchConfig.FromJson("{\"MinStaff\":[1,2]}").MinStaff.Length);
    }
}
