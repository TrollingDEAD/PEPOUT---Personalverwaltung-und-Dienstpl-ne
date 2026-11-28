using Pepout.Core.Models;
using Pepout.Core.Planning;
using Xunit;

namespace Pepout.Core.Tests;

public class DayProfileTests
{
    private static readonly Department Sales = new() { Id = 1, Name = "Verkauf", CountsAsSales = true };
    private static Employee Emp(int id) => new() { Id = id, LastName = $"P{id}", Department = Sales, DepartmentId = 1, WeeklyHours = 40 };

    private static BranchConfig Cfg() => new()
    {
        MinStaff = [2, 2, 2, 2, 2, 2, 0], CashSkill = "", CloseSkill = "", State = "SN", OpenFrom = new(9, 30), OpenTo = new(20, 0),
    };

    [Fact]
    public void Holiday_is_closed_by_default_and_can_be_switched_off()
    {
        var holiday = new DateOnly(2026, 5, 1);   // Tag der Arbeit, Freitag
        var cfg = Cfg();

        Assert.True(cfg.ProfileFor(holiday).Closed);
        cfg.ClosedOnHolidays = false;
        Assert.False(cfg.ProfileFor(holiday).Closed);
        Assert.Equal(2, cfg.ProfileFor(holiday).MinStaff);
    }

    [Fact]
    public void Override_can_close_a_normal_day_or_open_a_sunday_with_other_hours()
    {
        var cfg = Cfg();
        var tuesday = new DateOnly(2026, 3, 3);
        var sunday = new DateOnly(2026, 3, 8);
        cfg.DayOverrides.Add(new DayOverride { Date = tuesday, Closed = true, Note = "Inventur" });
        cfg.DayOverrides.Add(new DayOverride { Date = sunday, From = new(13, 0), To = new(18, 0), MinStaff = 3, Note = "Verkaufsoffen" });

        Assert.True(cfg.ProfileFor(tuesday).Closed);
        Assert.Equal("Inventur", cfg.ProfileFor(tuesday).Label);

        var open = cfg.ProfileFor(sunday);
        Assert.False(open.Closed);
        Assert.Equal(3, open.MinStaff);
        Assert.True(open.Contains(new TimeOnly(14, 0)));
        Assert.False(open.Contains(new TimeOnly(10, 0)));
    }

    [Fact]
    public void Staffing_is_not_checked_on_closed_days_and_only_inside_special_hours()
    {
        var cfg = Cfg();
        var monday = new DateOnly(2026, 3, 2);
        cfg.DayOverrides.Add(new DayOverride { Date = monday, Closed = true });
        cfg.DayOverrides.Add(new DayOverride { Date = monday.AddDays(1), From = new(13, 0), To = new(15, 0) });
        var ctx = new WeekContext(monday, cfg, [Emp(1), Emp(2)], []);

        var staffing = WeekChecker.Run(ctx).Single(r => r.Key == "staffing");

        // Montag geschlossen: keine Meldung; Dienstag nur 13–15 Uhr (4 Halbstunden), Mi–Sa je ganzer Tag
        Assert.DoesNotContain(staffing.Items, i => i.Date == monday);
        var tuesday = staffing.Items.Single(i => i.Date == monday.AddDays(1));
        Assert.Equal(new TimeOnly(13, 0), tuesday.Gap!.From);
        Assert.Equal(new TimeOnly(15, 0), tuesday.Gap.To);
    }

    [Fact]
    public void Work_on_an_open_special_holiday_is_not_flagged_and_closed_override_days_do_not_count_as_vacation()
    {
        var cfg = Cfg();
        var holiday = new DateOnly(2026, 5, 1);
        cfg.DayOverrides.Add(new DayOverride { Date = holiday, From = new(10, 0), To = new(16, 0) });
        var work = new ShiftAssignment { EmployeeId = 1, Date = holiday, Kind = AssignmentKind.Work, Start = new(10, 0), End = new(16, 0), BreakMinutes = 30 };

        var result = WeekChecker.Run(new WeekContext(new DateOnly(2026, 4, 27), cfg, [Emp(1)], [work]));
        Assert.Equal(CheckSeverity.Ok, result.Single(r => r.Key == "holiday").Severity);

        var tuesday = new DateOnly(2026, 3, 3);
        cfg.DayOverrides.Add(new DayOverride { Date = tuesday, Closed = true });
        var days = VacationRules.CountedDays(new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 4), cfg);
        Assert.DoesNotContain(tuesday, days);
        Assert.Equal(2, days.Count);
    }

    [Fact]
    public void Config_survives_a_json_round_trip_with_overrides()
    {
        var cfg = Cfg();
        cfg.DayOverrides.Add(new DayOverride { Date = new DateOnly(2026, 12, 24), From = new(9, 30), To = new(14, 0), Note = "Heiligabend" });

        var back = BranchConfig.FromJson(cfg.ToJson());

        var o = Assert.Single(back.DayOverrides);
        Assert.Equal(new TimeOnly(14, 0), o.To);
        Assert.Null(o.MinStaff);
    }
}
