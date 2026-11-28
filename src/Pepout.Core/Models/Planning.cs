using Pepout.Core.Planning;

namespace Pepout.Core.Models;

/// <summary>Fähigkeit oder Qualifikation (z. B. Kasse, Führerschein, Ski einstellen).</summary>
public class Skill
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Mindestens so viele Personen mit dieser Fähigkeit sollen an Verkaufstagen anwesend sein.</summary>
    public int MinPresent { get; set; }
    public int SortOrder { get; set; }
}

public class EmployeeSkill
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public int SkillId { get; set; }
    /// <summary>Qualifikation gilt nur bis zu diesem Tag (z. B. Ersthelfer, Gabelstapler). null = unbefristet.</summary>
    public DateOnly? ExpiresOn { get; set; }
}

public enum VacationStatus { Open = 0, Approved = 1, Rejected = 2 }

public class VacationRequest
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public VacationStatus Status { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>Urlaubssperre. Ziel: "ALLE", ein Abteilungsname oder ein Mitarbeitername.</summary>
public class VacationBlock
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string Target { get; set; } = "ALLE";
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public string Reason { get; set; } = "";
}

public enum WishKind { Free = 0, OnlyEarly = 1, OnlyLate = 2, Unavailable = 3 }

/// <summary>Fester Wunsch je Wochentag (0 = Montag).</summary>
public class WishDay
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public int Weekday { get; set; }
    public WishKind Kind { get; set; }
}

public enum WishDateKind { WishFree = 0, Unavailable = 1 }

/// <summary>Wunsch oder Nichtverfügbarkeit für einen Zeitraum.</summary>
public class WishDate
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public WishDateKind Kind { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>Typische Woche je Person. Variante "A" oder "B".</summary>
public class StandardWeekEntry
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public string Variant { get; set; } = "A";
    public int Day { get; set; }
    public AssignmentKind Kind { get; set; }
    public TimeOnly? Start { get; set; }
    public TimeOnly? End { get; set; }
    public int BreakMinutes { get; set; }

    public ShiftEntry ToEntry() => new(Kind, Start, End, BreakMinutes);

    public void Apply(ShiftEntry e)
    {
        Kind = e.Kind; Start = e.Start; End = e.End; BreakMinutes = e.BreakMinutes;
    }
}
