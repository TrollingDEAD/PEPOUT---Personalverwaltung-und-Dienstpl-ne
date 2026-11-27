using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Core.Rules;

namespace Pepout.Core.Tests;

public class RosterValidatorTests
{
    private static ShiftAssignment A(int day, int sh, int eh, int emp = 1) => new()
    {
        EmployeeId = emp, Date = new DateOnly(2026, 1, day), Kind = AssignmentKind.Work,
        Start = new TimeOnly(sh, 0), End = new TimeOnly(eh, 0), BreakMinutes = 30
    };

    [Fact]
    public void LateThenEarly_ViolatesRestTime()
    {
        var result = new RosterValidator().Validate([A(5, 14, 22), A(6, 6, 14)]);
        Assert.Single(result);
        Assert.Contains("Ruhezeit", result[0].Message);
    }

    [Fact]
    public void RealisticShifts_ArePlausible()
    {
        // Spät (11:30–20:00) gefolgt von Früh (9:30) = 13,5 h Ruhe -> ok
        var late = A(5, 11, 20); late.Start = new(11, 30);
        var early = A(6, 9, 18); early.Start = new(9, 30);
        Assert.Empty(new RosterValidator().Validate([late, early]));
    }

    [Fact]
    public void SameDayDoubleBooking_IsOverlap()
    {
        var result = new RosterValidator(minRest: TimeSpan.Zero).Validate([A(5, 6, 14), A(5, 10, 18)]);
        Assert.Contains(result, v => v.Message.Contains("Überlappende"));
    }

    [Fact]
    public void NonWorkEntries_AreIgnored()
    {
        var vac = new ShiftAssignment { EmployeeId = 1, Date = new DateOnly(2026, 1, 5), Kind = AssignmentKind.Vacation };
        Assert.Empty(new RosterValidator().Validate([vac, A(5, 6, 14)]));
    }
}

public class ShiftParserTests
{
    private static readonly ShiftType[] Templates =
    [
        new() { Code = "1", Start = new(9, 30), End = new(18, 0), BreakMinutes = 30 },
    ];

    [Theory]
    [InlineData("9:30-18:00", "09:30–18:00", 30)]
    [InlineData("930-1800", "09:30–18:00", 30)]
    [InlineData("11-15", "11:00–15:00", 0)]
    [InlineData("9-17,45", "09:00–17:00", 45)]
    [InlineData("1", "09:30–18:00", 30)]
    public void ParsesWorkEntries(string input, string formatted, int brk)
    {
        var e = ShiftParser.Parse(input, Templates)!;
        Assert.Equal(AssignmentKind.Work, e.Kind);
        Assert.Equal(formatted, ShiftParser.Format(e));
        Assert.Equal(brk, e.BreakMinutes);
    }

    [Theory]
    [InlineData("u", AssignmentKind.Vacation)]
    [InlineData("KRANK", AssignmentKind.Sick)]
    [InlineData("frei", AssignmentKind.Free)]
    [InlineData("", AssignmentKind.Unplanned)]
    [InlineData("--", AssignmentKind.Unplanned)]
    public void ParsesStatus(string input, AssignmentKind kind) =>
        Assert.Equal(kind, ShiftParser.Parse(input, Templates)!.Kind);

    [Theory]
    [InlineData("quatsch")]
    [InlineData("25-26")]
    [InlineData("9-9")]
    public void RejectsInvalid(string input) => Assert.Null(ShiftParser.Parse(input, Templates));

    [Theory]
    [InlineData("9-16", 30)]     // 7 h  -> 30 Min
    [InlineData("9-18", 30)]     // 9 h  -> 30 Min
    [InlineData("9:30-20", 45)]  // 10,5 h -> 45 Min
    [InlineData("9-13", 0)]
    public void DefaultBreak_FollowsArbZG(string input, int expected) =>
        Assert.Equal(expected, ShiftParser.Parse(input, Templates)!.BreakMinutes);

    [Fact]
    public void Through_HasStandardTimesAndNetHours()
    {
        var e = ShiftParser.Parse("d", Templates)!;
        Assert.Equal(AssignmentKind.Through, e.Kind);
        Assert.Equal(9.75, e.NetHours);
        Assert.Equal("DURCH", ShiftParser.Format(e));
        Assert.Equal("09:30 - 20:00", ShiftParser.FormatPosting(e));
    }

    [Fact]
    public void Posting_UsesShortWords()
    {
        Assert.Equal("09:30 - 18:00", ShiftParser.FormatPosting(ShiftParser.Parse("9:30-18", Templates)!));
        Assert.Equal("Urlaub", ShiftParser.FormatPosting(ShiftParser.Parse("u", Templates)!));
        Assert.Equal("frei", ShiftParser.FormatPosting(ShiftParser.Parse("frei", Templates)!));
        Assert.Equal("", ShiftParser.FormatPosting(ShiftEntry.Unplanned));
    }

    [Fact]
    public void WeekHours_CreditsAbsenceDays_UpTo5()
    {
        var vac = new ShiftEntry(AssignmentKind.Vacation);
        var work = ShiftParser.Parse("9:30-18", Templates)!;   // 8 h netto

        Assert.Equal(40, WeekHours.Calculate(Enumerable.Repeat(vac, 7), 40));            // 7 Urlaubstage -> 5 zählen
        Assert.Equal(48, WeekHours.Calculate([work, vac, vac, vac, vac, vac], 40));      // 8 + 5×8
        Assert.Equal(32, WeekHours.Calculate(Enumerable.Repeat(work, 4), 40));
        Assert.Equal(16, WeekHours.Calculate(Enumerable.Repeat(work, 2), 0));            // Aushilfe ohne Soll
    }

    [Fact]
    public void NetHours_SubtractBreak() =>
        Assert.Equal(8.0, ShiftParser.Parse("9:30-18:00", Templates)!.NetHours);

    [Fact]
    public void MondayOf_Sunday_ReturnsPreviousMonday() =>
        Assert.Equal(new DateOnly(2026, 11, 23), WeekMath.MondayOf(new DateOnly(2026, 11, 29)));

    [Fact]
    public void IsoWeek_Matches_Sheet() =>
        Assert.Equal(48, WeekMath.IsoWeek(new DateOnly(2026, 11, 23)));
}
