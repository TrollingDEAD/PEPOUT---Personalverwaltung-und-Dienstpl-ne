using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.Data;

public record WeekData(
    IReadOnlyList<Employee> Employees,
    IReadOnlyList<ShiftAssignment> Assignments,
    IReadOnlyDictionary<int, string> Notes,
    IReadOnlyList<ShiftType> Templates,
    WeekExtras Extras,
    IReadOnlyList<ShiftAssignment>? Before = null);

/// <summary>Lädt alles, was für die Anzeige und Prüfung einer Woche einer Filiale nötig ist.</summary>
public class WeekRepository(IDbContextFactory<PepoutDbContext> dbFactory)
{
    // Auswertungen laden oft dasselbe Jahr; solange nichts gespeichert wurde, genügt der Zwischenspeicher.
    private readonly Dictionary<string, (long Version, object Value)> _cache = [];
    private readonly object _gate = new();

    private async Task<T> CachedAsync<T>(string key, Func<Task<T>> load) where T : class
    {
        var version = DataVersion.Current;
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var hit) && hit.Version == version) return (T)hit.Value;
        }
        var value = await load();
        lock (_gate)
        {
            if (_cache.Count > 40) _cache.Clear();
            _cache[key] = (version, value);
        }
        return value;
    }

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

        var skills = await db.Skills.AsNoTracking().Where(s => s.BranchId == branchId).OrderBy(s => s.SortOrder).ToListAsync();
        var links = await db.EmployeeSkills.AsNoTracking().Where(l => ids.Contains(l.EmployeeId)).ToListAsync();
        // Abgelaufene Qualifikationen gelten nicht mehr; Ablaufdaten kommen separat für die Prüfung mit
        var valid = links.Where(l => l.ExpiresOn is null || l.ExpiresOn >= monday).ToList();
        var byEmployee = valid.GroupBy(l => l.EmployeeId)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<int>)g.Select(l => l.SkillId).ToHashSet());
        var expiries = links.Where(l => l.ExpiresOn is not null).Select(l => new SkillExpiry(l.EmployeeId, l.SkillId, l.ExpiresOn!.Value)).ToList();
        var wishDays = await db.WishDays.AsNoTracking().Where(w => ids.Contains(w.EmployeeId)).ToListAsync();
        var wishDates = await db.WishDates.AsNoTracking().Where(w => ids.Contains(w.EmployeeId) && w.To >= monday && w.From <= end).ToListAsync();
        var contracts = await db.Contracts.AsNoTracking().Where(c => ids.Contains(c.EmployeeId)).ToListAsync();
        ContractRules.Apply(employees, contracts, monday);

        var before = await db.Assignments.AsNoTracking()
            .Where(a => ids.Contains(a.EmployeeId) && a.Date >= monday.AddDays(-7) && a.Date < monday).ToListAsync();

        return new WeekData(employees, assignments, notes, templates, new WeekExtras(skills, byEmployee, wishDays, wishDates, expiries), before);
    }

    /// <summary>Alle Einträge eines Zeitraums für die Personen einer Filiale (für Auswertungen).</summary>
    public Task<IReadOnlyList<ShiftAssignment>> LoadRangeAsync(int branchId, DateOnly from, DateOnly to) =>
        CachedAsync($"range|{branchId}|{from:yyyyMMdd}|{to:yyyyMMdd}", async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            return (IReadOnlyList<ShiftAssignment>)await db.Assignments.AsNoTracking()
                .Where(a => a.Employee!.BranchId == branchId && a.Date >= from && a.Date <= to).ToListAsync();
        });

    /// <summary>Plan eines Zeitraums, überlagert mit den gebuchten Ist-Zeiten (für Stundenkonten).</summary>
    public Task<IReadOnlyList<ShiftAssignment>> LoadRangeActualAsync(int branchId, DateOnly from, DateOnly to) =>
        CachedAsync($"actual|{branchId}|{from:yyyyMMdd}|{to:yyyyMMdd}", async () =>
        {
            var plan = await LoadRangeAsync(branchId, from, to);
            await using var db = await dbFactory.CreateDbContextAsync();
            var bookings = await db.TimeBookings.AsNoTracking()
                .Where(b => db.Employees.Any(e => e.Id == b.EmployeeId && e.BranchId == branchId) && b.Date >= from && b.Date <= to).ToListAsync();
            return bookings.Count == 0 ? plan : ActualHours.Overlay(plan, bookings);
        });

    public async Task<IReadOnlyList<TimeBooking>> LoadBookingsAsync(int branchId, DateOnly from, DateOnly to)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.TimeBookings.AsNoTracking()
            .Where(b => db.Employees.Any(e => e.Id == b.EmployeeId && e.BranchId == branchId) && b.Date >= from && b.Date <= to)
            .OrderBy(b => b.Date).ThenBy(b => b.Start).ToListAsync();
    }

    public async Task<IReadOnlyList<EmployeeContract>> LoadContractsAsync(int branchId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Contracts.AsNoTracking().Where(c => db.Employees.Any(e => e.Id == c.EmployeeId && e.BranchId == branchId)).ToListAsync();
    }

    /// <summary>Fähigkeiten und Wünsche für einen Zeitraum (z. B. zur Prüfung von Urlaubsanträgen).</summary>
    public async Task<WeekExtras> LoadExtrasAsync(int branchId, DateOnly from, DateOnly to)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var ids = await db.Employees.AsNoTracking().Where(e => e.BranchId == branchId && e.IsActive).Select(e => e.Id).ToListAsync();
        var skills = await db.Skills.AsNoTracking().Where(s => s.BranchId == branchId).OrderBy(s => s.SortOrder).ToListAsync();
        var links = await db.EmployeeSkills.AsNoTracking().Where(l => ids.Contains(l.EmployeeId)).ToListAsync();
        var valid = links.Where(l => l.ExpiresOn is null || l.ExpiresOn >= from).ToList();
        var byEmployee = valid.GroupBy(l => l.EmployeeId)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<int>)g.Select(l => l.SkillId).ToHashSet());
        var expiries = links.Where(l => l.ExpiresOn is not null).Select(l => new SkillExpiry(l.EmployeeId, l.SkillId, l.ExpiresOn!.Value)).ToList();
        var wishDays = await db.WishDays.AsNoTracking().Where(w => ids.Contains(w.EmployeeId)).ToListAsync();
        var wishDates = await db.WishDates.AsNoTracking().Where(w => ids.Contains(w.EmployeeId) && w.To >= from && w.From <= to).ToListAsync();
        return new WeekExtras(skills, byEmployee, wishDays, wishDates, expiries);
    }

    public async Task<IReadOnlyList<Employee>> LoadEmployeesAsync(int branchId, bool onlyActive = true)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var list = await db.Employees.AsNoTracking().Include(e => e.Department)
            .Where(e => e.BranchId == branchId && (!onlyActive || e.IsActive)).ToListAsync();
        return [.. list.OrderBy(e => e.Department?.SortOrder ?? int.MaxValue).ThenBy(e => e.SortOrder)
            .ThenBy(e => e.LastName, StringComparer.CurrentCulture)];
    }
}
