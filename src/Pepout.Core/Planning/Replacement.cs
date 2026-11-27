using Pepout.Core.Models;

namespace Pepout.Core.Planning;

/// <param name="Score">Höher = besser geeignet.</param>
/// <param name="Notes">Hinweise zur Person (Soll, Wünsche, Status).</param>
public record Candidate(Employee Employee, double Score, string Info, IReadOnlyList<string> Notes, ShiftEntry Proposed);

/// <summary>Einsatz-Assistent: wer kann eine Lücke füllen?</summary>
public static class ReplacementFinder
{
    private static readonly TimeSpan MinRest = TimeSpan.FromHours(11);

    /// <param name="excludeEmployeeId">Person, die ausfällt (Ausfall-Szenario).</param>
    public static IReadOnlyList<Candidate> Find(Gap gap, WeekContext ctx, int? excludeEmployeeId = null) =>
        Find(gap, ctx, excludeEmployeeId is { } id ? new HashSet<int> { id } : null);

    /// <param name="exclude">Personen, die nicht in Frage kommen (z. B. mehrere Ausfälle).</param>
    public static IReadOnlyList<Candidate> Find(Gap gap, WeekContext ctx, IReadOnlySet<int>? exclude)
    {
        var span = gap.To > gap.From ? gap.To - gap.From : TimeSpan.FromHours(24) - (gap.From - gap.To);
        var proposed = new ShiftEntry(AssignmentKind.Work, gap.From, gap.To, BreakRules.Default(span));
        var skillId = string.IsNullOrWhiteSpace(gap.Skill) ? (int?)null
            : ctx.X.Skills.FirstOrDefault(s => s.Name.Equals(gap.Skill, StringComparison.OrdinalIgnoreCase))?.Id;
        var result = new List<Candidate>();
        // Verstöße, die schon vor dem Vorschlag bestehen, dürfen den Vorschlag nicht verhindern.
        var baseline = WeekChecker.RunPersonRules(ctx).SelectMany(r => r.Items.Select(i => r.Key + i.Text)).ToHashSet();

        foreach (var e in ctx.Employees)
        {
            if (exclude is not null && exclude.Contains(e.Id)) continue;
            if (e.Department is { CountsAsSales: false }) continue;
            if (skillId is { } sid && !ctx.X.Has(e.Id, sid)) continue;

            var own = ctx.Assignments.Where(a => a.EmployeeId == e.Id).ToList();
            var today = own.FirstOrDefault(a => a.Date == gap.Date);
            var notes = new List<string>();
            var score = 100.0;

            if (today is not null)
            {
                if (today.Kind is AssignmentKind.Vacation or AssignmentKind.Sick or AssignmentKind.School or AssignmentKind.Seminar) continue;
                if (today.IsWork) continue;
                if (today.Kind == AssignmentKind.Free) notes.Add("hat frei / Gleitzeit");
            }
            else if (e.WeeklyHours <= 0) notes.Add("Aushilfe auf Abruf");

            var wish = WishRules.Evaluate(e.Id, gap.Date, proposed, ctx.Config, ctx.X.WishDays, ctx.X.WishDates);
            if (wish.Hard is not null) continue;
            if (wish.Soft is not null) { notes.Add(wish.Soft); score -= 15; }

            // Ruhezeit zum Vortag und zum Folgetag
            var prev = own.Where(a => a.IsWork && a.Date == gap.Date.AddDays(-1)).OrderByDescending(a => a.EndsAt).FirstOrDefault();
            if (prev is not null && gap.Date.ToDateTime(gap.From) - prev.EndsAt < MinRest) continue;
            var next = own.Where(a => a.IsWork && a.Date == gap.Date.AddDays(1)).OrderBy(a => a.StartsAt).FirstOrDefault();
            var gapEnd = gap.Date.ToDateTime(gap.From) + span;
            if (next is not null && next.StartsAt - gapEnd < MinRest) continue;

            // Verbindliche Regeln: Personenregeln, Tage am Stück, Feiertag
            var hypothetical = new ShiftAssignment { EmployeeId = e.Id, Date = gap.Date };
            hypothetical.Apply(proposed);
            var probe = ctx with { Assignments = [.. ctx.Assignments, hypothetical] };
            var blocked = false;
            foreach (var r in WeekChecker.RunPersonRules(probe))
            {
                foreach (var item in r.Items.Where(i => i.EmployeeId == e.Id && !baseline.Contains(r.Key + i.Text)))
                {
                    if (r.Severity == CheckSeverity.Error) { blocked = true; break; }
                    notes.Add(item.Text[(item.Text.IndexOf(':') + 1)..].Trim());
                    score -= 10;
                }
                if (blocked) break;
            }
            if (blocked) continue;

            // Stundenkonto der Woche
            var entries = own.Select(a => a.ToEntry()).ToList();
            var current = WeekHours.Calculate(entries, e.WeeklyHours);
            var after = current + proposed.NetHours;
            string info;
            if (e.WeeklyHours > 0)
            {
                var open = e.WeeklyHours - current;
                score += Math.Clamp(open, -20, 20);
                if (after > e.WeeklyHours + ctx.Config.WeekDiffWarn) { notes.Add("würde über Soll kommen"); score -= 10; }
                info = $"Soll {e.WeeklyHours:0.#} · bisher {current:0.#} → {after:0.#} Std";
            }
            else
            {
                score += 5;
                info = $"bisher {current:0.#} → {after:0.#} Std";
            }

            result.Add(new Candidate(e, score, info, notes, proposed));
        }
        return [.. result.OrderByDescending(c => c.Score).ThenBy(c => c.Employee.LastName, StringComparer.CurrentCulture)];
    }
}
