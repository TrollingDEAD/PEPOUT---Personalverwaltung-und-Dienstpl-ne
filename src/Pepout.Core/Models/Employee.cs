namespace Pepout.Core.Models;

public class Employee
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string Salutation { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string PersonnelNumber { get; set; } = "";
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public bool IsTrainee { get; set; }
    /// <summary>Zusatz hinter dem Namen, z. B. "WS".</summary>
    public string Role { get; set; } = "";
    /// <summary>Reihenfolge innerhalb der Abteilung im Plan.</summary>
    public int SortOrder { get; set; }
    public double WeeklyHours { get; set; } = 40;
    /// <summary>Urlaubsanspruch pro Jahr in Tagen.</summary>
    public int VacationDays { get; set; } = 30;
    /// <summary>Stundenkonto-Übertrag zum Jahresbeginn.</summary>
    public double CarryHours { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Brutto-Stundenlohn für Kostenplanung und Verdienstgrenzen (0 = nicht hinterlegt).</summary>
    public double HourlyRate { get; set; }
    /// <summary>Monatliche Verdienstgrenze, z. B. bei Minijob (0 = keine).</summary>
    public double MonthlyEarningsLimit { get; set; }
    public DateOnly? ProbationEnd { get; set; }
    public DateOnly? ContractEnd { get; set; }

    public string FullName => $"{LastName}, {FirstName}";

    /// <summary>Anzeige wie im Dienstplan: "Frau Muster (Azubi)".</summary>
    public string DisplayName
    {
        get
        {
            var name = string.Join(' ', new[] { Salutation, LastName }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var suffix = IsTrainee ? "Azubi" : Role;
            return string.IsNullOrWhiteSpace(suffix) ? name : $"{name} ({suffix})";
        }
    }
}
