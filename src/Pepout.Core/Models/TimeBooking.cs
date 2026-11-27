using Pepout.Core.Planning;

namespace Pepout.Core.Models;

/// <summary>Tatsächlich gearbeitete Zeit (Ist). Pro Person und Tag sind mehrere Buchungen möglich, z. B. geteilte Dienste.</summary>
public class TimeBooking
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public int BreakMinutes { get; set; }
    public string Note { get; set; } = "";

    public ShiftEntry ToEntry() => new(AssignmentKind.Work, Start, End, BreakMinutes);
    public double NetHours => ToEntry().NetHours;
}

public static class ActualHours
{
    /// <summary>Nettostunden aller Buchungen eines Tages.</summary>
    public static double Net(IEnumerable<TimeBooking> bookings) => bookings.Sum(b => b.NetHours);

    /// <summary>
    /// Legt die Ist-Buchungen über den Plan: Tage mit Buchungen zählen mit den gebuchten Zeiten, alle anderen Tage mit dem Plan.
    /// Die Ergebnisse sind nur zum Rechnen gedacht und werden nicht gespeichert.
    /// </summary>
    public static IReadOnlyList<ShiftAssignment> Overlay(IEnumerable<ShiftAssignment> plan, IEnumerable<TimeBooking> bookings)
    {
        var booked = bookings.GroupBy(b => (b.EmployeeId, b.Date)).ToDictionary(g => g.Key, g => g.ToList());
        var result = new List<ShiftAssignment>();
        foreach (var a in plan)
        {
            if (booked.ContainsKey((a.EmployeeId, a.Date))) continue;
            result.Add(a);
        }
        foreach (var ((employee, date), list) in booked)
            foreach (var b in list)
                result.Add(new ShiftAssignment { EmployeeId = employee, Date = date, Kind = AssignmentKind.Work, Start = b.Start, End = b.End, BreakMinutes = b.BreakMinutes });
        return result;
    }
}
