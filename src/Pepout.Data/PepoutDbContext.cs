using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;

namespace Pepout.Data;

public class PepoutDbContext(DbContextOptions<PepoutDbContext> options) : DbContext(options)
{
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<ShiftType> ShiftTypes => Set<ShiftType>();
    public DbSet<ShiftAssignment> Assignments => Set<ShiftAssignment>();
    public DbSet<WeekNote> WeekNotes => Set<WeekNote>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Employee>(e =>
        {
            e.Ignore(x => x.FullName);
            e.Ignore(x => x.DisplayName);
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<ShiftAssignment>(e =>
        {
            e.Ignore(x => x.IsWork);
            e.Ignore(x => x.StartsAt);
            e.Ignore(x => x.EndsAt);
            e.HasIndex(x => new { x.EmployeeId, x.Date }).IsUnique();
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<WeekNote>().HasIndex(x => new { x.EmployeeId, x.WeekStart }).IsUnique();

        b.Entity<Department>().HasData(
            new Department { Id = 1, Name = "Kasse", SortOrder = 1 },
            new Department { Id = 2, Name = "Ganz-Jahres-Sport", SortOrder = 2 },
            new Department { Id = 3, Name = "Outdoor HW", SortOrder = 3 },
            new Department { Id = 4, Name = "Outdoor TEX", SortOrder = 4 },
            new Department { Id = 5, Name = "Hartware u. Schuhe", SortOrder = 5 },
            new Department { Id = 6, Name = "Aushilfen", SortOrder = 6 },
            new Department { Id = 7, Name = "Lager", SortOrder = 7, CountsAsSales = false },
            new Department { Id = 8, Name = "Büro", SortOrder = 8, CountsAsSales = false });

        b.Entity<ShiftType>().HasData(
            new ShiftType { Id = 1, Name = "Früh", Code = "1", Start = new(9, 30), End = new(18, 0), BreakMinutes = 30 },
            new ShiftType { Id = 2, Name = "Spät", Code = "2", Start = new(11, 30), End = new(20, 0), BreakMinutes = 30 },
            new ShiftType { Id = 3, Name = "Büro", Code = "3", Start = new(9, 0), End = new(17, 30), BreakMinutes = 30 });
    }
}
