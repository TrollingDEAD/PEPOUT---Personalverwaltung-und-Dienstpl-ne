using Pepout.Core.Models;

namespace Pepout.Core.Planning;

public record ShiftEntry(AssignmentKind Kind, TimeOnly? Start = null, TimeOnly? End = null, int BreakMinutes = 0)
{
    public static readonly ShiftEntry Unplanned = new(AssignmentKind.Unplanned);

    /// <summary>Brutto-Dauer; Ende ≤ Beginn bedeutet Ende am Folgetag.</summary>
    public TimeSpan Span => Kind == AssignmentKind.Work && Start is { } s && End is { } e
        ? (e > s ? e - s : TimeSpan.FromHours(24) - (s - e))
        : TimeSpan.Zero;

    public double NetHours => Math.Max(0, (Span - TimeSpan.FromMinutes(BreakMinutes)).TotalHours);
}
