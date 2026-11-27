namespace Pepout.Core.Models;

public class Department
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }

    /// <summary>Zählt in der Früh-/Spät-Besetzung (Verkauf) mit.</summary>
    public bool CountsAsSales { get; set; } = true;
}
