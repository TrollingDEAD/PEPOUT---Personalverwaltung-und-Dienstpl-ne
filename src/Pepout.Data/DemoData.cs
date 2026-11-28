using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.Data;

/// <summary>Frei erfundene Beispieldaten zum Ausprobieren. Alle Personen tragen eine Personalnummer mit „DEMO-“ und lassen sich wieder entfernen.</summary>
public static class DemoData
{
    public const string Marker = "DEMO-";

    private static readonly (string Salutation, string Name, string Department, double Hours, bool Cash)[] People =
    [
        ("Frau", "Sonne", "Kasse", 40, true), ("Herr", "Mond", "Kasse", 40, true), ("Frau", "Stern", "Kasse", 30, true),
        ("Herr", "Wolke", "Verkauf", 40, true), ("Frau", "Regen", "Verkauf", 40, false), ("Herr", "Wind", "Verkauf", 40, false),
        ("Frau", "Nebel", "Verkauf", 30, false), ("Herr", "Hagel", "Verkauf", 40, false), ("Frau", "Tau", "Verkauf", 20, false),
        ("Herr", "Blitz", "Lager", 40, false), ("Frau", "Dunst", "Lager", 40, false), ("Herr", "Frost", "Büro", 40, false),
    ];

    public static async Task<bool> HasDemoAsync(IDbContextFactory<PepoutDbContext> factory, int branchId)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Employees.AnyAsync(e => e.BranchId == branchId && e.PersonnelNumber.StartsWith(Marker));
    }

    /// <summary>Legt zwölf Beispielpersonen, Standardwochen A/B und die Pläne der aktuellen und nächsten Woche an.</summary>
    public static async Task SeedAsync(IDbContextFactory<PepoutDbContext> factory, int branchId, DateOnly today)
    {
        await using var db = await factory.CreateDbContextAsync();
        var departments = await db.Departments.Where(d => d.BranchId == branchId).ToListAsync();
        var skills = await db.Skills.Where(s => s.BranchId == branchId).ToListAsync();
        var created = new List<Employee>();

        for (var i = 0; i < People.Length; i++)
        {
            var (sal, name, dept, hours, cash) = People[i];
            var d = departments.FirstOrDefault(x => x.Name == dept) ?? departments.First();
            var e = new Employee
            {
                BranchId = branchId, Salutation = sal, LastName = name, FirstName = "Beispiel", DepartmentId = d.Id, SortOrder = i + 1,
                WeeklyHours = hours, VacationDays = 30, PersonnelNumber = $"{Marker}{i + 1:00}",
            };
            db.Employees.Add(e);
            created.Add(e);
        }
        await db.SaveChangesAsync();

        foreach (var (e, i) in created.Select((e, i) => (e, i)))
            if (People[i].Cash)
                foreach (var s in skills.Where(s => s.MinPresent > 0)) db.EmployeeSkills.Add(new EmployeeSkill { EmployeeId = e.Id, SkillId = s.Id });

        var early = new ShiftEntry(AssignmentKind.Work, new TimeOnly(9, 30), new TimeOnly(18, 0), 30);
        var late = new ShiftEntry(AssignmentKind.Work, new TimeOnly(11, 30), new TimeOnly(20, 0), 30);
        ShiftEntry? Pattern(int person, int day, bool variantB)
        {
            var hours = People[person].Hours;
            var workDays = (int)Math.Round(hours / 8);
            var off = (person + (variantB ? 1 : 0)) % 5;          // freier Werktag, rotiert
            var days = Enumerable.Range(0, 6).Where(d => d != off || workDays >= 6).ToList();
            if (workDays < 5) days = days.Take(workDays).ToList();
            else if (workDays == 5 && days.Count > 5) days.Remove(days.Last());
            if (!days.Contains(day)) return null;
            return (person + (variantB ? 1 : 0) + day / 3) % 2 == 0 ? early : late;
        }

        foreach (var variant in new[] { "A", "B" })
            for (var p = 0; p < created.Count; p++)
                for (var day = 0; day < 6; day++)
                    if (Pattern(p, day, variant == "B") is { } entry)
                    {
                        var s = new StandardWeekEntry { EmployeeId = created[p].Id, Variant = variant, Day = day };
                        s.Apply(entry);
                        db.StandardWeek.Add(s);
                    }

        // Pläne der aktuellen und der nächsten Woche aus der passenden Variante
        var monday = WeekMath.MondayOf(today);
        for (var w = 0; w < 2; w++)
        {
            var m = monday.AddDays(7 * w);
            var variantB = WeekMath.IsoWeek(m) % 2 == 0;
            for (var p = 0; p < created.Count; p++)
                for (var day = 0; day < 6; day++)
                    if (Pattern(p, day, variantB) is { } entry)
                    {
                        var a = new ShiftAssignment { EmployeeId = created[p].Id, Date = m.AddDays(day) };
                        a.Apply(entry);
                        db.Assignments.Add(a);
                    }
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Entfernt alle Beispielpersonen samt ihrer Pläne, Wünsche und Buchungen (Kaskade).</summary>
    public static async Task<int> RemoveAsync(IDbContextFactory<PepoutDbContext> factory, int branchId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var demo = await db.Employees.Where(e => e.BranchId == branchId && e.PersonnelNumber.StartsWith(Marker)).ToListAsync();
        db.Employees.RemoveRange(demo);
        await db.SaveChangesAsync();
        return demo.Count;
    }
}
