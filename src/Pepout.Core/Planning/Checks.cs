using Pepout.Core.Models;
using Pepout.Core.Rules;

namespace Pepout.Core.Planning;

public enum ShiftClass { Early, Mid, Late }

public static class ShiftClassifier
{
    /// <summary>Früh = Beginn vor der Früh-Grenze, Spät = Ende ab der Spät-Grenze, alles andere Mittel.</summary>
    public static ShiftClass Classify(ShiftEntry e, BranchConfig c)
    {
        if (!e.HasTimes) return ShiftClass.Mid;
        if (e.Start!.Value < c.EarlyBefore) return ShiftClass.Early;
        if (e.End!.Value >= c.LateFrom || e.End!.Value <= e.Start!.Value) return ShiftClass.Late;
        return ShiftClass.Mid;
    }
}

public record Coverage(int Early, int Mid, int Late);

public static class CoverageCalculator
{
    /// <summary>
    /// Anwesende Verkaufskräfte je Schichtart; nur Abteilungen mit "CountsAsSales".
    /// "Durch"-Schichten (ganzer Tag) zählen sowohl in Früh als auch in Spät, unabhängig von der Abteilung.
    /// </summary>
    public static Coverage For(DateOnly day, IEnumerable<ShiftAssignment> assignments,
        IReadOnlyDictionary<int, Employee> employees, BranchConfig config)
    {
        int early = 0, mid = 0, late = 0;
        foreach (var a in assignments.Where(a => a.Date == day && a.IsWork))
        {
            var entry = a.ToEntry();
            if (entry.Kind == AssignmentKind.Through) { early++; late++; continue; }
            if (!employees.TryGetValue(a.EmployeeId, out var e) || e.Department is not { CountsAsSales: true }) continue;
            switch (ShiftClassifier.Classify(entry, config))
            {
                case ShiftClass.Early: early++; break;
                case ShiftClass.Late: late++; break;
                default: mid++; break;
            }
        }
        return new Coverage(early, mid, late);
    }
}

/// <summary>Anwesenheit je Halbstunde über die Öffnungszeit.</summary>
public static class SlotCoverage
{
    public static IReadOnlyList<TimeOnly> Slots(BranchConfig c)
    {
        var list = new List<TimeOnly>();
        for (var t = c.OpenFrom; t < c.OpenTo && list.Count < 48; t = t.AddMinutes(30)) list.Add(t);
        return list;
    }

    /// <returns>counts[Tag 0..6][Slot]: anwesende Verkaufskräfte.</returns>
    public static int[][] Count(DateOnly monday, IEnumerable<ShiftAssignment> assignments,
        IReadOnlyDictionary<int, Employee> employees, BranchConfig c)
    {
        var slots = Slots(c);
        var result = Enumerable.Range(0, 7).Select(_ => new int[slots.Count]).ToArray();
        foreach (var a in assignments.Where(a => a.IsWork))
        {
            if (!employees.TryGetValue(a.EmployeeId, out var e) || e.Department is not { CountsAsSales: true }) continue;
            var d = a.Date.DayNumber - monday.DayNumber;
            if (d is < 0 or > 6) continue;
            var start = a.Start!.Value.ToTimeSpan();
            var end = a.End!.Value > a.Start!.Value ? a.End.Value.ToTimeSpan() : TimeSpan.FromHours(24);
            for (var i = 0; i < slots.Count; i++)
            {
                var s = slots[i].ToTimeSpan();
                if (start < s + TimeSpan.FromMinutes(30) && end > s) result[d][i]++;
            }
        }
        return result;
    }
}

public enum CheckSeverity { Ok, Warning, Error }

/// <param name="EmployeeId">Betroffene Person (falls zutreffend).</param>
/// <param name="Date">Betroffener Tag (falls zutreffend).</param>
public record CheckItem(int? EmployeeId, DateOnly? Date, string Text);

/// <param name="Total">Anzahl für die Anzeige, falls sie von der Listenlänge abweicht (z. B. Halbstunden statt Bereiche).</param>
public record CheckResult(string Key, string Title, CheckSeverity Severity, IReadOnlyList<CheckItem> Items, int? Total = null)
{
    public int Count => Total ?? Items.Count;
}

public record WeekContext(DateOnly Monday, BranchConfig Config, IReadOnlyList<Employee> Employees, IReadOnlyList<ShiftAssignment> Assignments);

/// <summary>Wochen-Check: prüft einen Plan gegen die Regeln der Filiale.</summary>
public static class WeekChecker
{
    private static readonly string[] Days = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];

    public static IReadOnlyList<CheckResult> Run(WeekContext ctx)
    {
        var emp = ctx.Employees.ToDictionary(e => e.Id);
        var results = new List<CheckResult>
        {
            Staffing(ctx, emp),
            Breaks(ctx, emp),
            WorkTimeLaw(ctx, emp),
            VacationLimit(ctx),
            TargetDeviation(ctx),
            NoEntry(ctx),
        };
        return results;
    }

    private static CheckResult Make(string key, string title, CheckSeverity bad, List<CheckItem> items) =>
        new(key, title, items.Count == 0 ? CheckSeverity.Ok : bad, items);

    private static string Hm(TimeOnly t) => t.ToString("HH\\:mm");

    private static CheckResult Staffing(WeekContext ctx, Dictionary<int, Employee> emp)
    {
        var slots = SlotCoverage.Slots(ctx.Config);
        var counts = SlotCoverage.Count(ctx.Monday, ctx.Assignments, emp, ctx.Config);
        var items = new List<CheckItem>();
        var slotTotal = 0;
        for (var d = 0; d < 7; d++)
        {
            var min = ctx.Config.MinStaff[d];
            if (min <= 0) continue;
            for (var i = 0; i < slots.Count; i++)
            {
                if (counts[d][i] >= min) continue;
                slotTotal++;
                var from = i;
                var worst = counts[d][i];
                while (i + 1 < slots.Count && counts[d][i + 1] < min) { i++; worst = Math.Min(worst, counts[d][i]); }
                items.Add(new CheckItem(null, ctx.Monday.AddDays(d),
                    $"{Days[d]} {Hm(slots[from])}–{Hm(slots[i].AddMinutes(30))}: nur {worst} von {min}"));
            }
        }
        // Zählung in Halbstunden wie im bisherigen Blatt, die Liste fasst Bereiche zusammen.
        return new CheckResult("staffing", "Besetzung unter Minimum (Halbstd.)",
            slotTotal == 0 ? CheckSeverity.Ok : CheckSeverity.Error, items, slotTotal);
    }

    private static CheckResult Breaks(WeekContext ctx, Dictionary<int, Employee> emp)
    {
        var items = new List<CheckItem>();
        foreach (var a in ctx.Assignments.Where(a => a.IsWork))
        {
            var e = a.ToEntry();
            var legal = BreakRules.Default(e.Span);
            if (e.BreakMinutes < legal)
                items.Add(new CheckItem(a.EmployeeId, a.Date,
                    $"{Name(emp, a.EmployeeId)}, {Days[a.Date.DayNumber - ctx.Monday.DayNumber]}: Pause {e.BreakMinutes} statt {legal} Min"));
        }
        return Make("breaks", "Pausen zu knapp (Tage)", CheckSeverity.Error, items);
    }

    private static CheckResult WorkTimeLaw(WeekContext ctx, Dictionary<int, Employee> emp)
    {
        var items = new RosterValidator().Validate(ctx.Assignments)
            .Select(v => new CheckItem(v.EmployeeId, v.Date,
                $"{Name(emp, v.EmployeeId)}, {Days[v.Date.DayNumber - ctx.Monday.DayNumber]}: {v.Message}"))
            .ToList();
        return Make("law", "Arbeitszeitrecht (Verstöße)", CheckSeverity.Error, items);
    }

    private static CheckResult VacationLimit(WeekContext ctx)
    {
        var items = new List<CheckItem>();
        for (var d = 0; d < 7; d++)
        {
            var date = ctx.Monday.AddDays(d);
            var n = ctx.Assignments.Count(a => a.Date == date && a.Kind == AssignmentKind.Vacation);
            if (n > ctx.Config.MaxVacationParallel)
                items.Add(new CheckItem(null, date, $"{Days[d]}: {n} gleichzeitig im Urlaub (erlaubt {ctx.Config.MaxVacationParallel})"));
        }
        return Make("vacation", "Urlaub über Limit (Tage)", CheckSeverity.Warning, items);
    }

    private static CheckResult TargetDeviation(WeekContext ctx)
    {
        var items = new List<CheckItem>();
        foreach (var e in ctx.Employees.Where(e => e.WeeklyHours > 0))
        {
            var entries = ctx.Assignments.Where(a => a.EmployeeId == e.Id).Select(a => a.ToEntry());
            var diff = WeekHours.Calculate(entries, e.WeeklyHours) - e.WeeklyHours;
            if (Math.Abs(diff) >= ctx.Config.WeekDiffWarn)
                items.Add(new CheckItem(e.Id, null, $"{e.DisplayName}: {(diff > 0 ? "+" : "")}{diff:0.00} Std zum Soll"));
        }
        return Make("target", "Soll-Abweichung (Personen)", CheckSeverity.Warning, items);
    }

    private static CheckResult NoEntry(WeekContext ctx)
    {
        var withEntries = ctx.Assignments.Select(a => a.EmployeeId).ToHashSet();
        var items = ctx.Employees.Where(e => !withEntries.Contains(e.Id))
            .Select(e => new CheckItem(e.Id, null, $"{e.DisplayName}: keine Einträge in dieser Woche")).ToList();
        return Make("empty", "Ohne Eintrag (Personen)", CheckSeverity.Warning, items);
    }

    private static string Name(Dictionary<int, Employee> emp, int id) => emp.TryGetValue(id, out var e) ? e.DisplayName : "?";
}
