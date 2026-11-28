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
    public DbSet<Skill> Skills => Set<Skill>();
    public DbSet<EmployeeSkill> EmployeeSkills => Set<EmployeeSkill>();
    public DbSet<VacationRequest> VacationRequests => Set<VacationRequest>();
    public DbSet<VacationBlock> VacationBlocks => Set<VacationBlock>();
    public DbSet<WishDay> WishDays => Set<WishDay>();
    public DbSet<WishDate> WishDates => Set<WishDate>();
    public DbSet<StandardWeekEntry> StandardWeek => Set<StandardWeekEntry>();
    public DbSet<TimeBooking> TimeBookings => Set<TimeBooking>();
    public DbSet<EmployeeContract> Contracts => Set<EmployeeContract>();
    public DbSet<PlanPublication> Publications => Set<PlanPublication>();
    public DbSet<AuditEntry> AuditLog => Set<AuditEntry>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<SwapOffer> SwapOffers => Set<SwapOffer>();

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

        b.Entity<Skill>(e =>
        {
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.BranchId, x.Name }).IsUnique();
        });

        b.Entity<EmployeeSkill>(e =>
        {
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Skill>().WithMany().HasForeignKey(x => x.SkillId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.EmployeeId, x.SkillId }).IsUnique();
        });

        b.Entity<VacationRequest>(e =>
        {
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.EmployeeId, x.From });
        });

        b.Entity<VacationBlock>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);

        b.Entity<WishDay>(e =>
        {
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.EmployeeId, x.Weekday }).IsUnique();
        });

        b.Entity<WishDate>().HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);

        b.Entity<EmployeeContract>(e =>
        {
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.EmployeeId, x.ValidFrom });
        });

        b.Entity<PlanPublication>(e =>
        {
            e.Ignore(x => x.Snapshot);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.BranchId, x.WeekStart, x.Version }).IsUnique();
        });

        b.Entity<AuditEntry>().HasIndex(x => x.At);
        b.Entity<AppUser>().HasIndex(x => x.Name).IsUnique();

        b.Entity<SwapOffer>(e =>
        {
            e.Ignore(x => x.Interested);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TimeBooking>(e =>
        {
            e.Ignore(x => x.NetHours);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.EmployeeId, x.Date });
        });

        b.Entity<StandardWeekEntry>(e =>
        {
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.EmployeeId, x.Variant, x.Day }).IsUnique();
        });
    }
}
