using Pepout.Core.Planning;

namespace Pepout.Core.Models;

public enum AssignmentKind
{
    Unplanned = 0,
    Work,
    Free,      // FREI / GLEITZEIT
    Vacation,  // URLAUB
    Sick,      // KRANK
    School,    // SCHULE
    Seminar,   // SEMINAR
    Through    // DURCH
}

/// <summary>Eintrag eines Mitarbeiters für einen Tag.</summary>
public class ShiftAssignment
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly Date { get; set; }
    public AssignmentKind Kind { get; set; }
    public TimeOnly? Start { get; set; }
    public TimeOnly? End { get; set; }
    public int BreakMinutes { get; set; }

    public ShiftEntry ToEntry() => new(Kind, Start, End, BreakMinutes);

    public void Apply(ShiftEntry e)
    {
        Kind = e.Kind; Start = e.Start; End = e.End; BreakMinutes = e.BreakMinutes;
    }

    public bool IsWork => Kind == AssignmentKind.Work && Start is not null && End is not null;
    public DateTime StartsAt => Date.ToDateTime(Start!.Value);
    public DateTime EndsAt => StartsAt + ToEntry().Span;
}

/// <summary>Wochenbemerkung pro Mitarbeiter (Spalte "Bemerkung").</summary>
public class WeekNote
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly WeekStart { get; set; }
    public string Text { get; set; } = "";
}
