using Pepout.Core.Models;
using Pepout.Core.Planning;
using Xunit;

namespace Pepout.Core.Tests;

public class CalendarExportTests
{
    private static readonly Employee Emp = new() { Id = 7, Salutation = "Frau", LastName = "Beispiel" };

    private static ShiftAssignment A(DateOnly d, AssignmentKind kind, string? from = null, string? to = null) => new()
    {
        EmployeeId = 7, Date = d, Kind = kind, Start = from is null ? null : TimeOnly.Parse(from), End = to is null ? null : TimeOnly.Parse(to), BreakMinutes = 30,
    };

    [Fact]
    public void Shifts_become_timed_events_and_vacation_an_all_day_event_but_sick_days_stay_out()
    {
        var day = new DateOnly(2026, 3, 2);
        var ics = CalendarExport.Build(Emp, [A(day, AssignmentKind.Work, "09:30", "18:00"), A(day.AddDays(1), AssignmentKind.Vacation), A(day.AddDays(2), AssignmentKind.Sick)],
            "Filiale Nord", new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc));

        Assert.StartsWith("BEGIN:VCALENDAR", ics);
        Assert.Contains("DTSTART:20260302T093000", ics);
        Assert.Contains("DTEND:20260302T180000", ics);
        Assert.Contains("SUMMARY:Dienst 09:30–18:00", ics);
        Assert.Contains("DTSTART;VALUE=DATE:20260303", ics);
        Assert.Contains("SUMMARY:Urlaub", ics);
        Assert.DoesNotContain("Krank", ics);
        Assert.Equal(2, ics.Split("BEGIN:VEVENT").Length - 1);
        Assert.All(ics.Split("\r\n"), line => Assert.True(line.Length <= 75, line));
    }

    [Fact]
    public void Overnight_shift_ends_on_the_next_day()
    {
        var ics = CalendarExport.Build(Emp, [A(new DateOnly(2026, 3, 2), AssignmentKind.Work, "22:00", "02:00")], "F");

        Assert.Contains("DTSTART:20260302T220000", ics);
        Assert.Contains("DTEND:20260303T020000", ics);
    }

    [Fact]
    public void Text_is_escaped()
    {
        var emp = new Employee { Id = 7, Salutation = "Frau", LastName = "Müller, Schmidt;" };
        var ics = CalendarExport.Build(emp, [], "F");

        Assert.Contains("X-WR-CALNAME:Dienstplan Frau Müller\\, Schmidt\\;", ics);
    }
}
