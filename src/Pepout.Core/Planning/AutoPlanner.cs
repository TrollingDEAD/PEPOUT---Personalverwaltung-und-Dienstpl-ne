using Pepout.Core.Models;
using Pepout.Core.Rules;

namespace Pepout.Core.Planning;

/// <param name="FromStandard">True: aus der Standardwoche, false: Lücke geschlossen.</param>
public record AutoChange(int EmployeeId, DateOnly Date, ShiftEntry Entry, string Reason, bool FromStandard, string Why = "");

public enum AutoStrategy { Balanced, HoursFirst, FairAndWishes }

/// <summary>Kennzahlen zum Vergleichen von Planungsvarianten.</summary>
/// <param name="OpenGaps">Lücken, die niemand füllen konnte.</param>
/// <param name="HoursDeviation">Summe der Abweichungen vom Soll in Stunden (kleiner ist besser).</param>
/// <param name="WishConflicts">Eingetragene Dienste, bei denen ein weicher Wunsch nicht erfüllt wird.</param>
/// <param name="BurdenSpread">Unterschied zwischen der meist- und der wenigstbelasteten Person bei Spät- und Wochenenddiensten.</param>
public record AutoPlanMetrics(int OpenGaps, double HoursDeviation, int WishConflicts, int BurdenSpread);

public record AutoPlanVariant(string Name, string Description, AutoPlanResult Result, AutoPlanMetrics Metrics);

/// <param name="Skipped">Standardwochen-Einträge, die wegen Wünschen oder Regeln nicht übernommen wurden.</param>
/// <param name="Open">Lücken, für die niemand passend gefunden wurde.</param>
public record AutoPlanResult(IReadOnlyList<AutoChange> Changes, IReadOnlyList<string> Skipped, IReadOnlyList<string> Open)
{
    public int FromStandard => Changes.Count(c => c.FromStandard);
    public int FromGaps => Changes.Count(c => !c.FromStandard);
}

/// <summary>
/// Füllt eine Woche automatisch: zuerst aus der Standardwoche (ohne Wünsche, Personenregeln und Arbeitszeitrecht zu verletzen),
/// dann werden Lücken in Besetzung, Kasse, Abschluss und eigenen Regeln mit den bestgeeigneten Personen geschlossen.
/// Vorhandene Einträge werden nie verändert.
/// </summary>
public static class AutoPlanner
{
    private static readonly string[] Days = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];
    private static readonly TimeSpan MaxChunk = TimeSpan.FromHours(8.5);

    /// <summary>Drei Planungsvarianten mit Kennzahlen: ausgewogen, Stunden zuerst, fair und wunschfreundlich.</summary>
    public static IReadOnlyList<AutoPlanVariant> Variants(WeekContext ctx, IReadOnlyList<(int EmployeeId, int Day, ShiftEntry Entry)> standard)
    {
        var defs = new[]
        {
            (AutoStrategy.Balanced, "Ausgewogen", "Beste Eignung nach Stunden bis zum Soll, Wünschen und Ruhezeit."),
            (AutoStrategy.HoursFirst, "Stunden zuerst", "Bevorzugt Personen mit den meisten offenen Soll-Stunden: gleicht Konten schnell aus."),
            (AutoStrategy.FairAndWishes, "Fair und wunschfreundlich", "Bevorzugt Personen ohne Wunschkonflikt und mit bisher wenigen Spät- und Wochenenddiensten."),
        };
        return [.. defs.Select(d =>
        {
            var result = Fill(ctx, standard, strategy: d.Item1);
            return new AutoPlanVariant(d.Item2, d.Item3, result, Measure(ctx, result));
        })];
    }

    /// <summary>Kennzahlen eines Ergebnisses: Lücken, Soll-Abweichung, Wunschkonflikte, Verteilung der Spät- und Wochenenddienste.</summary>
    public static AutoPlanMetrics Measure(WeekContext ctx, AutoPlanResult result)
    {
        var all = ctx.Assignments.ToList();
        foreach (var c in result.Changes)
        {
            var a = new ShiftAssignment { EmployeeId = c.EmployeeId, Date = c.Date };
            a.Apply(c.Entry);
            all.Add(a);
        }
        double deviation = 0;
        foreach (var e in ctx.Employees.Where(e => e.WeeklyHours > 0))
            deviation += Math.Abs(WeekHours.Calculate(all.Where(a => a.EmployeeId == e.Id).Select(a => a.ToEntry()), e.WeeklyHours) - e.WeeklyHours);

        var burden = ctx.Employees.Where(e => e.Department is { CountsAsSales: true } && e.WeeklyHours > 0)
            .Select(e => Burden(ctx, all, e.Id)).DefaultIfEmpty(0).ToList();
        var wishConflicts = result.Changes.Count(c => c.Why.Contains("wünscht", StringComparison.OrdinalIgnoreCase));
        return new AutoPlanMetrics(result.Open.Count, Math.Round(deviation, 1), wishConflicts, burden.Max() - burden.Min());
    }

    private static int Burden(WeekContext ctx, IEnumerable<ShiftAssignment> all, int employeeId) =>
        all.Count(a => a.EmployeeId == employeeId && a.IsWork &&
                       (a.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || ShiftClassifier.Classify(a.ToEntry(), ctx.Config) == ShiftClass.Late));

    private static IEnumerable<Candidate> Rank(IEnumerable<Candidate> candidates, AutoStrategy strategy, WeekContext ctx, List<ShiftAssignment> current)
    {
        switch (strategy)
        {
            case AutoStrategy.HoursFirst:
                return candidates.OrderByDescending(c => c.Employee.WeeklyHours - WeekHours.Calculate(current.Where(a => a.EmployeeId == c.Employee.Id).Select(a => a.ToEntry()), c.Employee.WeeklyHours))
                    .ThenByDescending(c => c.Score);
            case AutoStrategy.FairAndWishes:
                var all = ctx.Prior.Concat(current).ToList();
                return candidates.OrderBy(c => c.Notes.Count(n => n.Contains("wünscht", StringComparison.OrdinalIgnoreCase) || n.Contains("Wunsch", StringComparison.OrdinalIgnoreCase)))
                    .ThenBy(c => Burden(ctx, all, c.Employee.Id)).ThenByDescending(c => c.Score);
            default:
                return candidates;
        }
    }

    public static AutoPlanResult Fill(WeekContext ctx, IEnumerable<(int EmployeeId, int Day, ShiftEntry Entry)> standard, int maxSteps = 80,
        AutoStrategy strategy = AutoStrategy.Balanced)
    {
        var current = ctx.Assignments.ToList();
        var changes = new List<AutoChange>();
        var skipped = new List<string>();
        var byId = ctx.Employees.ToDictionary(e => e.Id);

        // 1. Standardwoche
        foreach (var s in standard.OrderBy(s => s.Day).ThenBy(s => s.EmployeeId))
        {
            if (!byId.TryGetValue(s.EmployeeId, out var e)) continue;
            if (s.Entry.Kind is not (AssignmentKind.Work or AssignmentKind.Through or AssignmentKind.Free)) continue;
            var date = ctx.Monday.AddDays(s.Day);
            if (current.Any(a => a.EmployeeId == e.Id && a.Date == date)) continue;

            var hypo = new ShiftAssignment { EmployeeId = e.Id, Date = date };
            hypo.Apply(s.Entry);
            if (s.Entry.HasTimes && BlockReason(ctx, current, hypo, e, strictWishes: true) is { } why)
            {
                skipped.Add($"{e.DisplayName}, {Days[s.Day]}: {why}");
                continue;
            }
            current.Add(hypo);
            changes.Add(new AutoChange(e.Id, date, s.Entry, "Standardwoche", true, "Entspricht der Standardwoche der Person"));
        }

        // 2. Lücken schließen
        var failed = new HashSet<string>();
        for (var step = 0; step < maxSteps; step++)
        {
            var c2 = ctx with { Assignments = current };
            var pick = NextGap(WeekChecker.Run(c2), failed);
            if (pick is null) break;
            var (result, item) = pick.Value;
            var gap = Trim(item.Gap!);

            var best = Rank(ReplacementFinder.Find(gap, c2), strategy, ctx, current)
                .Where(c => c.Employee.WeeklyHours > 0 && c.Employee.Department is not { CountsAsSales: false })
                .Where(c => !current.Any(a => a.EmployeeId == c.Employee.Id && a.Date == gap.Date))   // nie ein vorhandenes Feld überschreiben
                .Where(c =>
                {
                    var now = WeekHours.Calculate(current.Where(a => a.EmployeeId == c.Employee.Id).Select(a => a.ToEntry()), c.Employee.WeeklyHours);
                    return now + c.Proposed.NetHours <= c.Employee.WeeklyHours + 1;
                })
                .FirstOrDefault();

            if (best is null) { failed.Add(GapKey(item.Gap!)); continue; }

            var a = new ShiftAssignment { EmployeeId = best.Employee.Id, Date = gap.Date };
            a.Apply(best.Proposed);
            current.Add(a);
            var why = best.Info + (best.Notes.Count > 0 ? " · " + string.Join(", ", best.Notes) : "");
            changes.Add(new AutoChange(best.Employee.Id, gap.Date, best.Proposed, $"{result.Title}: {item.Text}", false, why));
        }

        var open = WeekChecker.Run(ctx with { Assignments = current })
            .Where(r => IsGapCheck(r.Key) && r.Severity != CheckSeverity.Ok)
            .SelectMany(r => r.Items.Where(i => i.Gap is not null).Select(i => $"{r.Title}: {i.Text}"))
            .ToList();
        return new AutoPlanResult(changes, skipped, open);
    }

    private static bool IsGapCheck(string key) => key is "cash" or "close" or "skills" or "trainee" or "staffing" || key.StartsWith("rule:", StringComparison.Ordinal);

    private static int Priority(string key) => key switch { "cash" => 0, "close" => 1, "skills" => 2, "trainee" => 4, "staffing" => 5, _ => 3 };

    private static (CheckResult, CheckItem)? NextGap(IEnumerable<CheckResult> results, HashSet<string> failed)
    {
        foreach (var r in results.Where(r => IsGapCheck(r.Key) && r.Severity != CheckSeverity.Ok).OrderBy(r => Priority(r.Key)))
            foreach (var i in r.Items.Where(i => i.Gap is not null))
                if (!failed.Contains(GapKey(i.Gap!))) return (r, i);
        return null;
    }

    private static string GapKey(Gap g) => $"{g.Date:yyyyMMdd}|{g.From:HH\\:mm}|{g.To:HH\\:mm}|{g.Skill}";

    /// <summary>Lange Lücken werden in Dienstlänge geschnitten; der Rest taucht im nächsten Durchgang wieder auf.</summary>
    private static Gap Trim(Gap g)
    {
        var span = g.To > g.From ? g.To - g.From : TimeSpan.FromHours(24) - (g.From - g.To);
        return span <= MaxChunk ? g : g with { To = g.From.Add(MaxChunk) };
    }

    /// <summary>Grund, warum der Eintrag nicht passt, oder null.</summary>
    private static string? BlockReason(WeekContext ctx, List<ShiftAssignment> current, ShiftAssignment hypo, Employee e, bool strictWishes)
    {
        var entry = hypo.ToEntry();
        var wish = WishRules.Evaluate(e.Id, hypo.Date, entry, ctx.Config, ctx.X.WishDays, ctx.X.WishDates);
        if (wish.Hard is not null) return wish.Hard;
        if (strictWishes && wish.Soft is not null) return wish.Soft;

        var after = current.Append(hypo).ToList();
        var before = new RosterValidator().Validate(current).Select(v => (v.EmployeeId, v.Date, v.Message)).ToHashSet();
        var law = new RosterValidator().Validate(after).FirstOrDefault(v => v.EmployeeId == e.Id && !before.Contains((v.EmployeeId, v.Date, v.Message)));
        if (law is not null) return law.Message.TrimEnd('.');

        var c1 = ctx with { Assignments = current };
        var c2 = ctx with { Assignments = after };
        var baseline = WeekChecker.RunPersonRules(c1).SelectMany(r => r.Items.Select(i => r.Key + i.Text)).ToHashSet();
        foreach (var r in WeekChecker.RunPersonRules(c2).Where(r => r.Severity == CheckSeverity.Error))
            if (r.Items.FirstOrDefault(i => i.EmployeeId == e.Id && !baseline.Contains(r.Key + i.Text)) is { } hit)
                return hit.Text[(hit.Text.IndexOf(':') + 1)..].Trim();
        return null;
    }
}
