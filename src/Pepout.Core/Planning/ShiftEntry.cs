using Pepout.Core.Models;

namespace Pepout.Core.Planning;

public record ShiftEntry(AssignmentKind Kind, TimeOnly? Start = null, TimeOnly? End = null, int BreakMinutes = 0)
{
    public static readonly ShiftEntry Unplanned = new(AssignmentKind.Unplanned);

    /// <summary>Arbeitseinträge mit Zeiten (Schicht oder "Durch").</summary>
    public bool HasTimes => Kind is AssignmentKind.Work or AssignmentKind.Through && Start is not null && End is not null;

    /// <summary>Abwesenheit, die Soll-Stunden gutschreibt.</summary>
    public bool IsAbsence => Kind is AssignmentKind.Vacation or AssignmentKind.Sick or AssignmentKind.School or AssignmentKind.Seminar;

    /// <summary>Brutto-Dauer; Ende ≤ Beginn bedeutet Ende am Folgetag.</summary>
    public TimeSpan Span => HasTimes
        ? (End!.Value > Start!.Value ? End.Value - Start.Value : TimeSpan.FromHours(24) - (Start.Value - End.Value))
        : TimeSpan.Zero;

    public double NetHours => Math.Max(0, (Span - TimeSpan.FromMinutes(BreakMinutes)).TotalHours);
}

public static class BreakRules
{
    /// <summary>Gesetzliche Mindestpause (ArbZG §4): über 6 h 30 Min, über 9 h 45 Min.</summary>
    public static int Default(TimeSpan span) => span > TimeSpan.FromHours(9) ? 45 : span > TimeSpan.FromHours(6) ? 30 : 0;
}

public static class WeekHours
{
    /// <summary>Gearbeitete Stunden plus Gutschrift für Abwesenheitstage (höchstens 5 Tage à Soll/5).</summary>
    public static double Calculate(IEnumerable<ShiftEntry> entries, double soll)
    {
        var list = entries.ToList();
        var absenceDays = Math.Min(list.Count(e => e.IsAbsence), 5);
        return list.Sum(e => e.NetHours) + absenceDays * soll / 5.0;
    }
}
