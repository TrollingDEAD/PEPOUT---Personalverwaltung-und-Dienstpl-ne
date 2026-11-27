using Pepout.Core.Models;

namespace Pepout.Core.Rules;

public enum Severity { Warning, Error }

public record RuleViolation(int EmployeeId, DateOnly Date, Severity Severity, string Message);

/// <summary>Prüft Dienstplan-Einträge gegen Arbeitszeitregeln (Standard: ArbZG).</summary>
public class RosterValidator(TimeSpan? minRest = null, TimeSpan? maxShift = null)
{
    private readonly TimeSpan _minRest = minRest ?? TimeSpan.FromHours(11);
    private readonly TimeSpan _maxShift = maxShift ?? TimeSpan.FromHours(10);

    public IReadOnlyList<RuleViolation> Validate(IEnumerable<ShiftAssignment> assignments)
    {
        var result = new List<RuleViolation>();
        foreach (var group in assignments.Where(a => a.IsWork).GroupBy(a => a.EmployeeId))
        {
            var ordered = group.OrderBy(a => a.StartsAt).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                var cur = ordered[i];
                // ArbZG §3: höchstens 10 Stunden Arbeitszeit – Pausen zählen nicht dazu.
                if (cur.ToEntry().NetHours > _maxShift.TotalHours)
                    result.Add(new(cur.EmployeeId, cur.Date, Severity.Error,
                        $"Arbeitszeit länger als {_maxShift.TotalHours:0.#} h."));

                if (i == 0) continue;
                var prev = ordered[i - 1];
                if (prev.EndsAt > cur.StartsAt)
                    result.Add(new(cur.EmployeeId, cur.Date, Severity.Error, "Überlappende Schichten."));
                else if (cur.StartsAt - prev.EndsAt < _minRest)
                    result.Add(new(cur.EmployeeId, cur.Date, Severity.Error,
                        $"Ruhezeit unter {_minRest.TotalHours:0.#} h."));
            }
        }
        return result;
    }
}
