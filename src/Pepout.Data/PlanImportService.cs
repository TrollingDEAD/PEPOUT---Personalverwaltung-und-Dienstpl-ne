using Microsoft.EntityFrameworkCore;
using Pepout.Core.Import;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.Data;

public record ImportResult(int NewEmployees, int UpdatedEmployees, int Entries, int NewDepartments);

/// <summary>Schreibt einen eingelesenen Wochenplan in die lokale Datenbank der aktuellen Filiale.</summary>
public class PlanImportService(IDbContextFactory<PepoutDbContext> dbFactory, BranchContext branch)
{
    /// <summary>Übernimmt Fähigkeiten und Stammdaten (Soll, Urlaubsanspruch, Übertrag) für Personen, die es in der Filiale schon gibt.</summary>
    public async Task<(int Skills, int Marks, int Staff)> ImportMasterAsync(SkillImport? skillImport, StaffMasterImport? staffImport)
    {
        var branchId = branch.Id;
        await using var db = await dbFactory.CreateDbContextAsync();
        var employees = await db.Employees.Where(e => e.BranchId == branchId).ToListAsync();

        Employee? Find(string raw)
        {
            var p = OdsPlanImporter.ParseName(raw);
            return employees.FirstOrDefault(e =>
                e.LastName.Equals(p.LastName, StringComparison.OrdinalIgnoreCase) &&
                e.FirstName.Equals(p.FirstName, StringComparison.OrdinalIgnoreCase));
        }

        int skillsDone = 0, marksDone = 0, staffDone = 0;

        if (skillImport is not null)
        {
            var skills = await db.Skills.Where(s => s.BranchId == branchId).ToListAsync();
            foreach (var col in skillImport.Skills)
            {
                var s = skills.FirstOrDefault(x => x.Name.Equals(col.Name, StringComparison.OrdinalIgnoreCase));
                if (s is null)
                {
                    s = new Skill { BranchId = branchId, Name = col.Name, SortOrder = skills.Count == 0 ? 1 : skills.Max(x => x.SortOrder) + 1 };
                    db.Skills.Add(s);
                    skills.Add(s);
                }
                s.MinPresent = col.MinPresent;
                skillsDone++;
            }
            await db.SaveChangesAsync();

            var byName = skills.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var (raw, names) in skillImport.Marks)
            {
                var emp = Find(raw);
                if (emp is null) continue;
                var wanted = names.Where(byName.ContainsKey).Select(n => byName[n].Id).ToHashSet();
                var existing = await db.EmployeeSkills.Where(l => l.EmployeeId == emp.Id).ToListAsync();
                db.EmployeeSkills.RemoveRange(existing.Where(l => !wanted.Contains(l.SkillId)));
                foreach (var id in wanted.Where(id => existing.All(l => l.SkillId != id)))
                    db.EmployeeSkills.Add(new EmployeeSkill { EmployeeId = emp.Id, SkillId = id });
                marksDone += wanted.Count;
            }
        }

        if (staffImport is not null)
        {
            foreach (var row in staffImport.Rows)
            {
                var emp = Find(row.Name);
                if (emp is null) continue;
                if (row.WeeklyHours is { } soll) emp.WeeklyHours = soll;
                emp.CarryHours = row.Carry;
                if (row.VacationDays is { } v) emp.VacationDays = v;
                staffDone++;
            }
        }

        await db.SaveChangesAsync();
        return (skillsDone, marksDone, staffDone);
    }

    /// <summary>Vorname/Nachname aller Personen der aktuellen Filiale (für die Import-Prüfung).</summary>
    public async Task<List<(string First, string Last)>> ExistingPeopleAsync()
    {
        var branchId = branch.Id;
        await using var db = await dbFactory.CreateDbContextAsync();
        var list = await db.Employees.AsNoTracking().Where(e => e.BranchId == branchId).Select(e => new { e.FirstName, e.LastName }).ToListAsync();
        return list.Select(e => (e.FirstName, e.LastName)).ToList();
    }

    public async Task<ImportResult> ImportAsync(ImportedPlan plan)
    {
        var branchId = branch.Id;
        await using var db = await dbFactory.CreateDbContextAsync();
        var departments = await db.Departments.Where(d => d.BranchId == branchId).ToListAsync();
        var employees = await db.Employees.Where(e => e.BranchId == branchId).ToListAsync();
        int newEmp = 0, updEmp = 0, newDept = 0, entries = 0;

        var matched = new List<(ImportedEmployee Src, Employee Emp)>();
        foreach (var src in plan.Employees)
        {
            var dept = departments.FirstOrDefault(d => d.Name.Equals(src.Department, StringComparison.OrdinalIgnoreCase));
            if (dept is null)
            {
                dept = new Department
                {
                    BranchId = branchId, Name = src.Department,
                    SortOrder = departments.Count == 0 ? 1 : departments.Max(d => d.SortOrder) + 1,
                    // Lager und Büro zählen nicht zur Verkaufsbesetzung
                    CountsAsSales = !(src.Department.Contains("Lager", StringComparison.OrdinalIgnoreCase) ||
                                      src.Department.Contains("Büro", StringComparison.OrdinalIgnoreCase)),
                };
                db.Departments.Add(dept);
                departments.Add(dept);
                newDept++;
            }

            var emp = employees.FirstOrDefault(e =>
                e.LastName.Equals(src.LastName, StringComparison.OrdinalIgnoreCase) &&
                e.FirstName.Equals(src.FirstName, StringComparison.OrdinalIgnoreCase));
            if (emp is null)
            {
                emp = new Employee { BranchId = branchId, LastName = src.LastName, FirstName = src.FirstName };
                db.Employees.Add(emp);
                employees.Add(emp);
                newEmp++;
            }
            else updEmp++;

            emp.Salutation = src.Salutation;
            emp.IsTrainee = src.IsTrainee;
            emp.Role = src.Role;
            emp.SortOrder = src.Order;
            if (src.WeeklyHours is { } soll) emp.WeeklyHours = soll;
            emp.IsActive = true;
            emp.Department = dept;
            matched.Add((src, emp));
        }
        await db.SaveChangesAsync();

        var from = plan.Monday;
        var to = plan.Monday.AddDays(6);
        var ids = matched.Select(m => m.Emp.Id).ToList();
        var existing = await db.Assignments.Where(a => ids.Contains(a.EmployeeId) && a.Date >= from && a.Date <= to).ToListAsync();
        var notes = await db.WeekNotes.Where(n => ids.Contains(n.EmployeeId) && n.WeekStart == from).ToListAsync();

        foreach (var (src, emp) in matched)
        {
            for (var d = 0; d < 7; d++)
            {
                var date = plan.Monday.AddDays(d);
                var a = existing.FirstOrDefault(x => x.EmployeeId == emp.Id && x.Date == date);
                var entry = src.Days[d];
                if (entry.Kind == AssignmentKind.Unplanned)
                {
                    if (a is not null) db.Assignments.Remove(a);
                    continue;
                }
                if (a is null) db.Assignments.Add(a = new ShiftAssignment { EmployeeId = emp.Id, Date = date });
                a.Apply(entry);
                entries++;
            }

            var note = notes.FirstOrDefault(n => n.EmployeeId == emp.Id);
            if (string.IsNullOrWhiteSpace(src.Note)) { if (note is not null) db.WeekNotes.Remove(note); }
            else
            {
                if (note is null) db.WeekNotes.Add(note = new WeekNote { EmployeeId = emp.Id, WeekStart = from });
                note.Text = src.Note;
            }
        }

        await db.SaveChangesAsync();
        return new ImportResult(newEmp, updEmp, entries, newDept);
    }
}
