using System.Globalization;
using Pepout.Core.Models;

namespace Pepout.Core.Planning;

public static class WeekMath
{
    public static DateOnly MondayOf(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    public static int IsoWeek(DateOnly d) => ISOWeek.GetWeekOfYear(d.ToDateTime(TimeOnly.MinValue));
}

public record Coverage(int Early, int Late);

public static class CoverageCalculator
{
    /// <summary>Früh = Beginn vor 11:00, Spät = Beginn ab 11:00; nur Abteilungen mit "CountsAsSales".</summary>
    public static Coverage For(DateOnly day, IEnumerable<ShiftAssignment> assignments, IReadOnlyDictionary<int, Employee> employees)
    {
        int early = 0, late = 0;
        foreach (var a in assignments.Where(a => a.Date == day && a.IsWork))
        {
            if (!employees.TryGetValue(a.EmployeeId, out var e) || e.Department is not { CountsAsSales: true }) continue;
            if (a.Start!.Value < new TimeOnly(11, 0)) early++; else late++;
        }
        return new Coverage(early, late);
    }
}
