using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;

namespace Pepout.Data;

/// <summary>Startet die Datenbank: Migrationen anwenden, Altbestand sichern, Standard-Filiale anlegen.</summary>
public static class DbInitializer
{
    /// <summary>
    /// Frühe Testversionen legten die Tabellen ohne Migrationsverlauf an. Eine solche Datei wird nicht
    /// verändert, sondern als Sicherung abgelegt – die App beginnt dann mit einer frischen Datenbank.
    /// </summary>
    public static string? BackupLegacyDatabase()
    {
        var path = DataPaths.Database;
        if (!File.Exists(path)) return null;

        bool legacy;
        using (var c = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT (SELECT COUNT(*) FROM sqlite_master WHERE name='Employees'), (SELECT COUNT(*) FROM sqlite_master WHERE name='__EFMigrationsHistory')";
            using var r = cmd.ExecuteReader();
            r.Read();
            legacy = r.GetInt32(0) > 0 && r.GetInt32(1) == 0;
        }
        if (!legacy) return null;

        SqliteConnection.ClearAllPools();
        Directory.CreateDirectory(DataPaths.Backups);
        var target = Path.Combine(DataPaths.Backups, $"legacy-{DateTime.Now:yyyyMMdd-HHmmss}.db");
        File.Move(path, target);
        foreach (var ext in new[] { "-wal", "-shm" })
            if (File.Exists(path + ext)) File.Delete(path + ext);
        return target;
    }

    public static async Task InitializeAsync(IDbContextFactory<PepoutDbContext> factory)
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.MigrateAsync();
        // Im gemeinsamen Ordner (Netzlaufwerk) ist der WAL-Modus unsicher: klassisches Journal verwenden.
        if (DataPaths.IsCustomFolder && Environment.GetEnvironmentVariable("PEPOUT_DATA") is not { Length: > 0 })
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;");
        if (!await db.Branches.AnyAsync())
        {
            var branch = new Branch { Name = "Meine Filiale", Config = new BranchConfig() };
            db.Branches.Add(branch);
            await db.SaveChangesAsync();
            await SeedDefaultsAsync(db, branch);
        }
    }

    /// <summary>Neutrale Standardwerte für eine neue Filiale: Abteilungen und Schichtvorlagen.</summary>
    public static async Task SeedDefaultsAsync(PepoutDbContext db, Branch branch)
    {
        var c = branch.Config;
        db.Departments.AddRange(
            new Department { BranchId = branch.Id, Name = "Kasse", SortOrder = 1 },
            new Department { BranchId = branch.Id, Name = "Verkauf", SortOrder = 2 },
            new Department { BranchId = branch.Id, Name = "Lager", SortOrder = 3, CountsAsSales = false },
            new Department { BranchId = branch.Id, Name = "Büro", SortOrder = 4, CountsAsSales = false });

        db.Skills.AddRange(
            new Skill { BranchId = branch.Id, Name = c.CashSkill, MinPresent = 1, SortOrder = 1 },
            new Skill { BranchId = branch.Id, Name = c.CloseSkill, MinPresent = 1, SortOrder = 2 });

        var shift = TimeSpan.FromHours(8.5);
        db.ShiftTypes.AddRange(
            new ShiftType { BranchId = branch.Id, Name = "Früh", Code = "1", Start = c.OpenFrom, End = c.OpenFrom.Add(shift), BreakMinutes = 30 },
            new ShiftType { BranchId = branch.Id, Name = "Spät", Code = "2", Start = c.OpenTo.Add(-shift), End = c.OpenTo, BreakMinutes = 30 },
            new ShiftType { BranchId = branch.Id, Name = "Büro", Code = "3", Start = new(9, 0), End = new(17, 30), BreakMinutes = 30 });
        await db.SaveChangesAsync();
    }
}

/// <summary>Die aktuell gewählte Filiale und ihre Regeln. Alle Seiten laden ihre Daten für <see cref="Id"/>.</summary>
public class BranchContext(IDbContextFactory<PepoutDbContext> factory)
{
    private BranchConfig _config = new();

    public IReadOnlyList<Branch> Branches { get; private set; } = [];
    public Branch Current { get; private set; } = new() { Name = "" };
    public int Id => Current.Id;
    public BranchConfig Config => _config;

    /// <summary>Filialwechsel oder geänderte Regeln.</summary>
    public event Action? Changed;

    /// <summary>Filiale angelegt, umbenannt oder gelöscht.</summary>
    public event Action? ListChanged;

    public async Task LoadAsync(int? preferredId = null)
    {
        await using var db = await factory.CreateDbContextAsync();
        Branches = await db.Branches.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.Name).ToListAsync();
        Current = Branches.FirstOrDefault(b => b.Id == preferredId) ?? Branches.First();
        _config = Current.Config;
    }

    public async Task SwitchAsync(int id)
    {
        if (id == Current.Id) return;
        await LoadAsync(id);
        Changed?.Invoke();
    }

    public async Task SaveConfigAsync(BranchConfig config)
    {
        await using var db = await factory.CreateDbContextAsync();
        var b = await db.Branches.FirstAsync(x => x.Id == Current.Id);
        b.Config = config;
        await db.SaveChangesAsync();
        await LoadAsync(Current.Id);
        Changed?.Invoke();
    }

    public async Task<Branch> CreateAsync(string name)
    {
        await using var db = await factory.CreateDbContextAsync();
        var branch = new Branch
        {
            Name = name.Trim(),
            SortOrder = (await db.Branches.MaxAsync(b => (int?)b.SortOrder) ?? 0) + 1,
            Config = new BranchConfig(),
        };
        db.Branches.Add(branch);
        await db.SaveChangesAsync();
        await DbInitializer.SeedDefaultsAsync(db, branch);
        await LoadAsync(Current.Id);
        ListChanged?.Invoke();
        return branch;
    }

    public async Task RenameAsync(int id, string name)
    {
        await using var db = await factory.CreateDbContextAsync();
        (await db.Branches.FirstAsync(b => b.Id == id)).Name = name.Trim();
        await db.SaveChangesAsync();
        await LoadAsync(Current.Id);
        ListChanged?.Invoke();
    }

    /// <summary>Löscht eine Filiale samt Mitarbeitern und Plänen. Die letzte Filiale bleibt immer erhalten.</summary>
    public async Task DeleteAsync(int id)
    {
        if (Branches.Count <= 1) throw new InvalidOperationException("Die letzte Filiale kann nicht gelöscht werden.");
        await using var db = await factory.CreateDbContextAsync();
        var empIds = await db.Employees.Where(e => e.BranchId == id).Select(e => e.Id).ToListAsync();
        db.WeekNotes.RemoveRange(db.WeekNotes.Where(n => empIds.Contains(n.EmployeeId)));
        db.Branches.Remove(await db.Branches.FirstAsync(b => b.Id == id));
        await db.SaveChangesAsync();
        var wasCurrent = id == Current.Id;
        await LoadAsync(wasCurrent ? null : Current.Id);
        ListChanged?.Invoke();
        if (wasCurrent) Changed?.Invoke();
    }
}
