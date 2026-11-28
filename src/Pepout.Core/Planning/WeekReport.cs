using Pepout.Core.Models;

namespace Pepout.Core.Planning;

public record ReportSection(string Title, IReadOnlyList<string> Lines, CheckSeverity Severity = CheckSeverity.Ok);

/// <summary>Wochenbericht für die Leitung: Befunde, Stundenabweichungen und Abwesenheiten auf einen Blick.</summary>
public record WeekReport(string Title, string Subtitle, IReadOnlyList<ReportSection> Sections)
{
    private static readonly string[] Days = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];

    public static WeekReport Build(WeekContext ctx, string branchName, IReadOnlyList<string>? changesSincePublish = null, string? publicationText = null)
    {
        var week = WeekMath.IsoWeek(ctx.Monday);
        var sections = new List<ReportSection>();
        var results = WeekChecker.Run(ctx);

        var open = results.Where(r => r.Severity != CheckSeverity.Ok).ToList();
        sections.Add(open.Count == 0
            ? new ReportSection("Prüfung", ["Keine Auffälligkeiten – der Plan erfüllt alle aktiven Regeln."])
            : new ReportSection($"Prüfung: {open.Sum(r => r.Count)} Hinweise", [.. open.SelectMany(r => r.Items.Take(8).Select(i => $"{r.Title}: {i.Text}")
                .Concat(r.Items.Count > 8 ? [$"{r.Title}: … und {r.Items.Count - 8} weitere"] : []))],
                open.Any(r => r.Severity == CheckSeverity.Error) ? CheckSeverity.Error : CheckSeverity.Warning));

        // Stunden gegenüber Soll
        var warn = Math.Max(0.5, ctx.Config.WeekDiffWarn);
        var byEmployee = ctx.Assignments.ToLookup(a => a.EmployeeId);
        var hours = ctx.Employees.Where(e => e.WeeklyHours > 0)
            .Select(e => (Emp: e, Delta: WeekHours.Calculate(byEmployee[e.Id].Select(a => a.ToEntry()), e.WeeklyHours) - e.WeeklyHours))
            .Where(x => Math.Abs(x.Delta) > warn).OrderByDescending(x => Math.Abs(x.Delta)).ToList();
        sections.Add(new ReportSection(hours.Count == 0 ? "Stunden" : $"Stunden: {hours.Count} Abweichungen über {warn:0.#} Std",
            hours.Count == 0 ? ["Alle liegen im Rahmen ihres Solls."] : [.. hours.Select(x => $"{x.Emp.DisplayName}: {(x.Delta > 0 ? "+" : "")}{x.Delta:0.0} Std")],
            hours.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Warning));

        // Abwesenheiten
        var away = new Dictionary<AssignmentKind, string> { [AssignmentKind.Vacation] = "Urlaub", [AssignmentKind.Sick] = "Krank", [AssignmentKind.School] = "Schule", [AssignmentKind.Seminar] = "Seminar" };
        var names = ctx.Employees.ToDictionary(e => e.Id, e => e.DisplayName);
        var absences = ctx.Assignments.Where(a => away.ContainsKey(a.Kind) && names.ContainsKey(a.EmployeeId))
            .GroupBy(a => (a.EmployeeId, a.Kind))
            .Select(g => $"{names[g.Key.EmployeeId]}: {away[g.Key.Kind]} ({string.Join(", ", g.OrderBy(a => a.Date).Select(a => Days[a.Date.DayNumber - ctx.Monday.DayNumber]))})")
            .Order().ToList();
        sections.Add(new ReportSection(absences.Count == 0 ? "Abwesenheiten" : $"Abwesenheiten: {absences.Count}", absences.Count == 0 ? ["Keine."] : absences));

        if (publicationText is not null)
        {
            var changes = changesSincePublish ?? [];
            var lines = new List<string> { publicationText };
            lines.AddRange(changes.Take(30));
            if (changes.Count > 30) lines.Add($"… und {changes.Count - 30} weitere");
            sections.Add(new ReportSection(changes.Count == 0 ? "Aushang" : $"Änderungen seit dem Aushang: {changes.Count}", lines,
                changes.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Warning));
        }

        return new WeekReport($"Wochenbericht KW {week}", $"{branchName} · {ctx.Monday:dd.MM.} – {ctx.Monday.AddDays(6):dd.MM.yyyy}", sections);
    }
}
