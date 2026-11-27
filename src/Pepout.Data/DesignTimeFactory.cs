using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Pepout.Data;

/// <summary>Nur für "dotnet ef migrations add" – zur Laufzeit wird die Factory der App verwendet.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<PepoutDbContext>
{
    public PepoutDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PepoutDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
