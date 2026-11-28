using Pepout.Core.Models;

namespace Pepout.Core.Planning;

/// <param name="Problems">Neue Verstöße, die der Tausch verursachen würde (Text je Meldung).</param>
public record SwapOption(Employee Other, ShiftEntry OtherEntry, IReadOnlyList<string> Problems, CheckSeverity Worst)
{
    public bool IsClean => Problems.Count == 0;
}

/// <summary>Schichttausch am selben Tag: A gibt seinen Dienst an B, B gibt seinen Eintrag (Dienst, Frei oder nichts) an A.</summary>
public static class ShiftSwapper
{
    private static readonly HashSet<AssignmentKind> Away = [AssignmentKind.Vacation, AssignmentKind.Sick, AssignmentKind.School, AssignmentKind.Seminar];

    public static IReadOnlyList<SwapOption> Options(WeekContext ctx, int employeeId, DateOnly date)
    {
        var mine = ctx.Assignments.FirstOrDefault(a => a.EmployeeId == employeeId && a.Date == date);
        if (mine is null || !mine.IsWork) return [];

        var baselineResults = WeekChecker.Run(ctx);
        var options = new List<SwapOption>();

        foreach (var other in ctx.Employees.Where(e => e.Id != employeeId))
        {
            var theirs = ctx.Assignments.FirstOrDefault(a => a.EmployeeId == other.Id && a.Date == date);
            if (theirs is not null && Away.Contains(theirs.Kind)) continue;        // Urlaub, Krank, Schule, Seminar tauscht man nicht
            if (theirs is not null && theirs.Kind == AssignmentKind.Free && other.Department is { CountsAsSales: false }) continue;

            var swapped = ctx.Assignments.Where(a => a != mine && a != theirs).ToList();
            var toOther = new ShiftAssignment { EmployeeId = other.Id, Date = date };
            toOther.Apply(mine.ToEntry());
            swapped.Add(toOther);
            if (theirs is not null && theirs.Kind != AssignmentKind.Unplanned)
            {
                var toMe = new ShiftAssignment { EmployeeId = employeeId, Date = date };
                toMe.Apply(theirs.ToEntry());
                swapped.Add(toMe);
            }

            var baseline = Findings(baselineResults, employeeId, other.Id);   // schon vorhandene Probleme beider Personen zählen nicht gegen den Tausch
            var results = WeekChecker.Run(ctx with { Assignments = swapped });
            var worst = CheckSeverity.Ok;
            var problems = new List<string>();
            foreach (var (identity, text) in Findings(results, employeeId, other.Id))
            {
                if (baseline.ContainsKey(identity)) continue;
                problems.Add(text);
                if (identity.Item2 > worst) worst = identity.Item2;
            }
            options.Add(new SwapOption(other, theirs?.ToEntry() ?? ShiftEntry.Unplanned, problems, worst));
        }

        return [.. options.OrderBy(o => o.Worst).ThenBy(o => o.Problems.Count).ThenBy(o => o.Other.LastName, StringComparer.CurrentCulture)];
    }

    // Meldungen, die eine der beiden Personen betreffen, plus Besetzung/Kasse/Abschluss/eigene Regeln (ohne Person).
    // Identität = Prüfung, Schwere und Meldung; bei der Soll-Abweichung zählt nur die Person, nicht die genaue Zahl.
    private static Dictionary<(string, CheckSeverity, string), string> Findings(IEnumerable<CheckResult> results, int a, int? b)
    {
        var set = new Dictionary<(string, CheckSeverity, string), string>();
        foreach (var r in results)
        {
            if (r.Severity == CheckSeverity.Ok || r.Key == "empty") continue;   // "Ohne Eintrag" ist beim Tausch kein Befund
            foreach (var i in r.Items)
            {
                var relevant = i.EmployeeId is null
                    ? r.Key is "staffing" or "cash" or "close" or "skills" or "trainee" || r.Key.StartsWith("rule:", StringComparison.Ordinal)
                    : i.EmployeeId == a || i.EmployeeId == b;
                if (!relevant) continue;
                var shown = $"{r.Title}: {i.Text}";
                var identity = r.Key == "target" ? $"{r.Title}: {i.Text[..Math.Max(0, i.Text.IndexOf(':'))]}" : shown;
                set[(r.Key, r.Severity, identity)] = shown;
            }
        }
        return set;
    }
}
