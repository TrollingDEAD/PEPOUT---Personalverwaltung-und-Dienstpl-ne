using Pepout.Core.Models;
using Xunit;

namespace Pepout.Core.Tests;

public class ActualHoursTests
{
    private static TimeBooking B(int emp, int day, string from, string to, int brk = 0) =>
        new() { EmployeeId = emp, Date = new DateOnly(2026, 3, day), Start = TimeOnly.Parse(from), End = TimeOnly.Parse(to), BreakMinutes = brk };

    private static ShiftAssignment A(int emp, int day, AssignmentKind kind, string? from = null, string? to = null, int brk = 0) =>
        new() { EmployeeId = emp, Date = new DateOnly(2026, 3, day), Kind = kind, Start = from is null ? null : TimeOnly.Parse(from), End = to is null ? null : TimeOnly.Parse(to), BreakMinutes = brk };

    [Fact]
    public void Several_bookings_per_day_are_summed()
    {
        var net = ActualHours.Net([B(1, 2, "08:00", "12:00"), B(1, 2, "14:00", "18:00")]);
        Assert.Equal(8.0, net);
    }

    [Fact]
    public void Break_is_deducted()
    {
        Assert.Equal(7.5, ActualHours.Net([B(1, 2, "09:00", "17:00", 30)]));
    }

    [Fact]
    public void Booked_days_replace_the_plan_other_days_stay()
    {
        var plan = new[] { A(1, 2, AssignmentKind.Work, "09:00", "17:00", 30), A(1, 3, AssignmentKind.Work, "09:00", "17:00", 30) };
        var result = ActualHours.Overlay(plan, [B(1, 2, "09:00", "19:00", 45)]);

        Assert.Equal(2, result.Count);
        Assert.Equal(9.25, result.Where(a => a.Date.Day == 2).Sum(a => a.ToEntry().NetHours));
        Assert.Equal(7.5, result.Where(a => a.Date.Day == 3).Sum(a => a.ToEntry().NetHours));
    }

    [Fact]
    public void Booking_wins_over_an_absence_entry()
    {
        var plan = new[] { A(1, 2, AssignmentKind.Sick) };
        var result = ActualHours.Overlay(plan, [B(1, 2, "10:00", "14:00")]);

        Assert.Single(result);
        Assert.Equal(AssignmentKind.Work, result[0].Kind);
    }
}
