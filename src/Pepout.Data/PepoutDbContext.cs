using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;

namespace Pepout.Data;

public class PepoutDbContext(DbContextOptions<PepoutDbContext> options) : DbContext(options)
{
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<ShiftType> ShiftTypes => Set<ShiftType>();
    public DbSet<ShiftAssignment> Assignments => Set<ShiftAssignment>();
    public DbSet<WeekNote> WeekNotes => Set<WeekNote>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Branch>(e =>
        {
            e.Ignore(x => x.Config);
            e.Property(x => x.Name).IsRequired();
        });

        b.Entity<Department>(e =>
        {
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.BranchId, x.Name }).IsUnique();
        });

        b.Entity<ShiftType>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);

        b.Entity<Employee>(e =>
        {
            e.Ignore(x => x.FullName);
            e.Ignore(x => x.DisplayName);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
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
    }
}
