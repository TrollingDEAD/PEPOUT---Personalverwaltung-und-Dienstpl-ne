using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;

namespace Pepout.Data;

public record WeekData(
    IReadOnlyList<Employee> Employees,
    IReadOnlyList<ShiftAssignment> Assignments,
    IReadOnlyDictionary<int, string> Notes,
    IReadOnlyList<ShiftType> Templates);

/// <summary>Lädt alles, was für die Anzeige und Prüfung einer Woche einer Filiale nötig ist.</summary>
public class WeekRepository(IDbContextFactory<PepoutDbContext> dbFactory)
{
    public async Task<WeekData> LoadAsync(int branchId, DateOnly monday)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var end = monday.AddDays(6);

        var employees = (await db.Employees.AsNoTracking().Include(e => e.Department)
                .Where(e => e.BranchId == branchId && e.IsActive).ToListAsync())
            .OrderBy(e => e.Department?.SortOrder ?? int.MaxValue)
            .ThenBy(e => e.SortOrder).ThenBy(e => e.LastName, StringComparer.CurrentCulture)
            .ToList();
        var ids = employees.Select(e => e.Id).ToList();

        var assignments = await db.Assignments.AsNoTracking()
            .Where(a => ids.Contains(a.EmployeeId) && a.Date >= monday && a.Date <= end).ToListAsync();
        var notes = await db.WeekNotes.AsNoTracking()
            .Where(n => n.WeekStart == monday && ids.Contains(n.EmployeeId))
            .ToDictionaryAsync(n => n.EmployeeId, n => n.Text);
        var templates = await db.ShiftTypes.AsNoTracking().Where(t => t.BranchId == branchId).ToListAsync();

        return new WeekData(employees, assignments, notes, templates);
    }
}
