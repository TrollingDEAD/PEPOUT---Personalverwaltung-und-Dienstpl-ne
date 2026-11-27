namespace Pepout.Core.Models;

/// <summary>Schichtvorlage, die im Plan per Kürzel (z. B. "1") eingetragen wird.</summary>
public class ShiftType
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public int BreakMinutes { get; set; } = 30;
}
