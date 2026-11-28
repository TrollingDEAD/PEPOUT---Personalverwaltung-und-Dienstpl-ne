using Pepout.Core.Models;
using Pepout.Core.Planning;
using Xunit;

namespace Pepout.Core.Tests;

public class ShiftSwapTests
{
    private static readonly Department Sales = new() { Id = 1, Name = "Verkauf", CountsAsSales = true };
    private static readonly DateOnly Monday = new(2026, 3, 2);
    private static Employee Emp(int id) => new() { Id = id, LastName = $"P{id}", Salutation = "Frau", Department = Sales, DepartmentId = 1, WeeklyHours = 40 };

    private static ShiftAssignment Work(int emp, int day, string from, string to) =>
        new() { EmployeeId = emp, Date = Monday.AddDays(day), Kind = AssignmentKind.Work, Start = TimeOnly.Parse(from), End = TimeOnly.Parse(to), BreakMinutes = 30 };

    private static BranchConfig Cfg() => new() { MinStaff = [0, 0, 0, 0, 0, 0, 0], CashSkill = "", CloseSkill = "" };

    [Fact]
    public void Only_works_for_a_working_person_and_skips_absences()
    {
        var absent = new ShiftAssignment { EmployeeId = 2, Date = Monday, Kind = AssignmentKind.Vacation };
        var ctx = new WeekContext(Monday, Cfg(), [Emp(1), Emp(2), Emp(3)], [Work(1, 0, "09:30", "18:00"), Work(1, 1, "09:30", "18:00"), absent]);

        var options = ShiftSwapper.Options(ctx, 1, Monday);

        Assert.DoesNotContain(options, o => o.Other.Id == 2);
        Assert.Contains(options, o => o.Other.Id == 3 && o.IsClean);
        Assert.Empty(ShiftSwapper.Options(ctx, 3, Monday));   // Person 3 arbeitet an dem Tag nicht
    }

    [Fact]
    public void Swap_that_breaks_a_person_rule_is_reported()
    {
        var cfg = Cfg();
        cfg.PersonRules.Add(new PersonRule { EmployeeId = 2, NoLate = true });
        var ctx = new WeekContext(Monday, cfg, [Emp(1), Emp(2)],
            [Work(1, 0, "11:30", "20:00"), Work(2, 0, "09:30", "18:00")]);

        var option = Assert.Single(ShiftSwapper.Options(ctx, 1, Monday));

        Assert.False(option.IsClean);
        Assert.Equal(CheckSeverity.Error, option.Worst);
        Assert.Contains(option.Problems, p => p.Contains("Spätschicht"));
    }

    [Fact]
    public void Existing_problems_do_not_count_against_the_swap()
    {
        var cfg = Cfg();
        cfg.PersonRules.Add(new PersonRule { EmployeeId = 2, NoLate = true });
        // Person 2 hat schon eine verbotene Spätschicht an einem anderen Tag – der Tausch am Montag ändert daran nichts.
        var ctx = new WeekContext(Monday, cfg, [Emp(1), Emp(2)],
            [Work(1, 0, "09:30", "18:00"), Work(2, 0, "09:30", "18:00"), Work(2, 1, "11:30", "20:00")]);

        var option = Assert.Single(ShiftSwapper.Options(ctx, 1, Monday));

        Assert.True(option.IsClean);
    }
}
