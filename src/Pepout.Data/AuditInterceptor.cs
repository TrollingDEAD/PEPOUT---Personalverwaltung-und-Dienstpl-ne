using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.Data;

/// <summary>Schreibt zu jeder gespeicherten Änderung an Plänen, Urlaub, Personal und Einstellungen einen Eintrag ins Änderungsprotokoll.</summary>
public sealed class AuditInterceptor(Func<string> currentUser) : SaveChangesInterceptor
{
    private const int BulkThreshold = 150;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Record(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Record(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Record(DbContext? db)
    {
        if (db is null) return;
        var changed = db.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Where(e => e.Entity is ShiftAssignment or VacationRequest or VacationBlock or Employee or TimeBooking or EmployeeContract
                                  or PlanPublication or SwapOffer or Branch or AppUser or Department or Skill or ShiftType)
            .ToList();
        if (changed.Count == 0) return;

        var user = currentUser();
        var now = DateTime.Now;
        var entries = new List<AuditEntry>();

        if (changed.Count > BulkThreshold)
        {
            // Sammeländerung (Import, Vorwoche kopieren …): eine Zeile je Art statt Tausender Einzelzeilen
            foreach (var g in changed.GroupBy(e => (Type: e.Entity.GetType().Name, e.State)))
                entries.Add(new AuditEntry { At = now, User = user, Action = Verb(g.Key.State), Entity = g.Key.Type, Key = "", Summary = $"{g.Count()} Einträge (Sammeländerung)" });
        }
        else
        {
            foreach (var e in changed) entries.Add(Describe(db, e, user, now));
        }
        db.Set<AuditEntry>().AddRange(entries);
    }

    private static string Verb(EntityState s) => s switch { EntityState.Added => "Angelegt", EntityState.Deleted => "Gelöscht", _ => "Geändert" };

    private static string EmployeeName(DbContext db, int id)
    {
        var e = db.Set<Employee>().Local.FirstOrDefault(x => x.Id == id) ?? db.Set<Employee>().AsNoTracking().FirstOrDefault(x => x.Id == id);
        return e?.DisplayName ?? $"Person {id}";
    }

    private static AuditEntry Describe(DbContext db, EntityEntry entry, string user, DateTime now)
    {
        var audit = new AuditEntry { At = now, User = user, Action = Verb(entry.State), Entity = entry.Entity.GetType().Name };
        switch (entry.Entity)
        {
            case ShiftAssignment a:
            {
                var after = a.ToEntry();
                var before = entry.State == EntityState.Modified
                    ? new ShiftEntry((AssignmentKind)entry.OriginalValues[nameof(ShiftAssignment.Kind)]!, (TimeOnly?)entry.OriginalValues[nameof(ShiftAssignment.Start)],
                        (TimeOnly?)entry.OriginalValues[nameof(ShiftAssignment.End)], (int)entry.OriginalValues[nameof(ShiftAssignment.BreakMinutes)]!)
                    : (ShiftEntry?)null;
                audit.Key = $"{a.EmployeeId}|{a.Date:yyyy-MM-dd}";
                audit.Summary = entry.State switch
                {
                    EntityState.Added => $"{EmployeeName(db, a.EmployeeId)}, {a.Date:dd.MM.}: {ShiftParser.Format(after)}",
                    EntityState.Deleted => $"{EmployeeName(db, a.EmployeeId)}, {a.Date:dd.MM.}: {ShiftParser.Format(after)} entfernt",
                    _ => $"{EmployeeName(db, a.EmployeeId)}, {a.Date:dd.MM.}: {ShiftParser.Format(before!)} → {ShiftParser.Format(after)}",
                };
                break;
            }
            case VacationRequest v:
                audit.Key = v.Id.ToString();
                audit.Summary = $"{EmployeeName(db, v.EmployeeId)}: {v.From:dd.MM.}–{v.To:dd.MM.yyyy}, {v.Status switch { VacationStatus.Approved => "genehmigt", VacationStatus.Rejected => "abgelehnt", _ => "offen" }}";
                break;
            case TimeBooking t:
                audit.Key = $"{t.EmployeeId}|{t.Date:yyyy-MM-dd}";
                audit.Summary = $"{EmployeeName(db, t.EmployeeId)}, {t.Date:dd.MM.}: {t.Start:HH\\:mm}–{t.End:HH\\:mm}";
                break;
            case Employee e:
                audit.Key = e.Id.ToString();
                audit.Summary = $"{e.DisplayName}" + (entry.State == EntityState.Modified ? ": Stammdaten geändert" : "");
                break;
            case EmployeeContract c:
                audit.Key = c.EmployeeId.ToString();
                audit.Summary = $"{EmployeeName(db, c.EmployeeId)}: Vertrag ab {c.ValidFrom:dd.MM.yyyy}, {c.WeeklyHours:0.#} Std";
                break;
            case PlanPublication p:
                audit.Key = $"{p.WeekStart:yyyy-MM-dd}|v{p.Version}";
                audit.Summary = $"Woche ab {p.WeekStart:dd.MM.yyyy} veröffentlicht (Stand {p.Version})";
                break;
            case Branch b:
                audit.Key = b.Id.ToString();
                audit.Summary = $"Filiale „{b.Name}“: Einstellungen oder Regeln";
                break;
            case AppUser u:
                audit.Key = u.Id.ToString();
                audit.Summary = $"Benutzer „{u.Name}“ ({u.Role})";   // nie Passwortdaten
                break;
            default:
                audit.Summary = entry.Entity.GetType().Name;
                break;
        }
        return audit;
    }
}
