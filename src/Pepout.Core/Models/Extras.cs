using System.Text.Json;
using Pepout.Core.Planning;

namespace Pepout.Core.Models;

/// <summary>Vertragsdaten mit Gültigkeit ab einem Datum. Der jüngste Eintrag, der zum Stichtag gilt, bestimmt Soll-Stunden und Urlaubsanspruch.</summary>
public class EmployeeContract
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly ValidFrom { get; set; }
    public double WeeklyHours { get; set; }
    public int VacationDays { get; set; }
    public double HourlyRate { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>Ein veröffentlichter Stand einer Woche (z. B. ausgehängt). Spätere Änderungen werden dagegen gehalten.</summary>
public class PlanPublication
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public DateOnly WeekStart { get; set; }
    public int Version { get; set; }
    public DateTime PublishedAt { get; set; }
    public string PublishedBy { get; set; } = "";
    public string Note { get; set; } = "";
    public string SnapshotJson { get; set; } = "[]";

    public IReadOnlyList<PlanSnapshotEntry> Snapshot
    {
        get => JsonSerializer.Deserialize<List<PlanSnapshotEntry>>(SnapshotJson) ?? [];
        set => SnapshotJson = JsonSerializer.Serialize(value);
    }
}

public record PlanSnapshotEntry(int EmployeeId, DateOnly Date, AssignmentKind Kind, TimeOnly? Start, TimeOnly? End, int BreakMinutes)
{
    public ShiftEntry ToEntry() => new(Kind, Start, End, BreakMinutes);
}

/// <summary>Änderungsprotokoll: wer hat wann was geändert.</summary>
public class AuditEntry
{
    public int Id { get; set; }
    public DateTime At { get; set; }
    public string User { get; set; } = "";
    /// <summary>Angelegt, Geändert oder Gelöscht.</summary>
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string Key { get; set; } = "";
    public string Summary { get; set; } = "";
}

public enum UserRole { Viewer = 0, Planner = 1, Manager = 2 }

/// <summary>Lokales Konto für die Anmeldung. Solange es keines gibt, startet die App ohne Anmeldung.</summary>
public class AppUser
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Salt { get; set; } = "";
    public UserRole Role { get; set; } = UserRole.Planner;
    public bool IsActive { get; set; } = true;
}

public enum SwapOfferStatus { Open = 0, Taken = 1, Cancelled = 2 }

/// <summary>Ein Dienst, den jemand abgeben möchte. Interessierte melden sich, die Leitung bestätigt.</summary>
public class SwapOffer
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly Date { get; set; }
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public SwapOfferStatus Status { get; set; }
    /// <summary>Kommagetrennte IDs der Interessierten.</summary>
    public string InterestedIds { get; set; } = "";
    public int? TakenByEmployeeId { get; set; }

    public IReadOnlyList<int> Interested
    {
        get => [.. InterestedIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];
        set => InterestedIds = string.Join(',', value.Distinct());
    }
}
