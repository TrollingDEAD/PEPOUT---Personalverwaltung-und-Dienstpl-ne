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

    public static bool Covers(ShiftAssignment a, TimeOnly slot)
    {
        var start = a.Start!.Value.ToTimeSpan();
        var end = a.End!.Value > a.Start!.Value ? a.End.Value.ToTimeSpan() : TimeSpan.FromHours(24);
        var s = slot.ToTimeSpan();
        return start < s + TimeSpan.FromMinutes(30) && end > s;
    }

    /// <summary>Anwesende je Tag und Halbstunde, gefiltert durch <paramref name="counts"/> (Standard: Verkaufskräfte).</summary>
    public static int[][] Count(DateOnly monday, IEnumerable<ShiftAssignment> assignments,
        IReadOnlyDictionary<int, Employee> employees, BranchConfig c, Func<Employee, bool>? counts = null)
    {
        counts ??= e => e.Department is { CountsAsSales: true };
        var slots = Slots(c);
        var result = Enumerable.Range(0, 7).Select(_ => new int[slots.Count]).ToArray();
        foreach (var a in assignments.Where(a => a.IsWork))
        {
            if (!employees.TryGetValue(a.EmployeeId, out var e) || !counts(e)) continue;
            var d = a.Date.DayNumber - monday.DayNumber;
            if (d is < 0 or > 6) continue;
            for (var i = 0; i < slots.Count; i++)
                if (Covers(a, slots[i])) result[d][i]++;
        }
        return result;
    }
}

public enum CheckSeverity { Ok, Warning, Error }

/// <summary>Eine Lücke im Plan, für die jemand gesucht werden kann.</summary>
public record Gap(DateOnly Date, TimeOnly From, TimeOnly To, string? Skill = null);

/// <param name="EmployeeId">Betroffene Person (falls zutreffend).</param>
/// <param name="Date">Betroffener Tag (falls zutreffend).</param>
/// <param name="Gap">Falls vorhanden: Lücke, für die "Wer kann einspringen?" angeboten wird.</param>
public record CheckItem(int? EmployeeId, DateOnly? Date, string Text, Gap? Gap = null);

/// <param name="Total">Anzahl für die Anzeige, falls sie von der Listenlänge abweicht (z. B. Halbstunden statt Bereiche).</param>
public record CheckResult(string Key, string Title, CheckSeverity Severity, IReadOnlyList<CheckItem> Items, int? Total = null)
{
    public int Count => Total ?? Items.Count;
}

/// <summary>Zusätzliche Stammdaten für die Prüfung: Fähigkeiten und Wünsche.</summary>
/// <summary>Eine befristete Qualifikation: ab diesem Tag gilt sie nicht mehr.</summary>
public record SkillExpiry(int EmployeeId, int SkillId, DateOnly On);

public record WeekExtras(
    IReadOnlyList<Skill> Skills,
    IReadOnlyDictionary<int, IReadOnlySet<int>> SkillsByEmployee,
    IReadOnlyList<WishDay> WishDays,
    IReadOnlyList<WishDate> WishDates,
    IReadOnlyList<SkillExpiry>? Expiries = null)
{
    public IReadOnlyList<SkillExpiry> Expiring => Expiries ?? [];
    public static readonly WeekExtras Empty = new([], new Dictionary<int, IReadOnlySet<int>>(), [], []);

    public bool Has(int employeeId, int skillId) =>
        SkillsByEmployee.TryGetValue(employeeId, out var set) && set.Contains(skillId);
}

public record WeekContext(DateOnly Monday, BranchConfig Config, IReadOnlyList<Employee> Employees,
    IReadOnlyList<ShiftAssignment> Assignments, WeekExtras? Extras = null, IReadOnlyList<ShiftAssignment>? Before = null)
{
    public WeekExtras X => Extras ?? WeekExtras.Empty;
    /// <summary>Einträge der Tage vor dieser Woche (für "Tage am Stück").</summary>
    public IReadOnlyList<ShiftAssignment> Prior => Before ?? [];
}

/// <summary>Wochen-Check: prüft einen Plan gegen die Regeln der Filiale.</summary>
public static partial class WeekChecker
{
    private static readonly string[] Days = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];

    public static IReadOnlyList<CheckResult> Run(WeekContext ctx)
    {
        var emp = ctx.Employees.ToDictionary(e => e.Id);
        var builtIn = ApplySettings(ctx.Config,
        [
            Staffing(ctx, emp),
            Cash(ctx),
            Closing(ctx),
            Skills(ctx),
            Breaks(ctx, emp),
            WorkTimeLaw(ctx, emp),
            VacationLimit(ctx),
            TargetDeviation(ctx),
            NoEntry(ctx),
            Wishes(ctx, emp),
            Consecutive(ctx, emp),
            HolidayWork(ctx, emp),
            TraineeAlone(ctx),
            PersonRules(ctx, emp),
            LateThenEarly(ctx, emp),
            Expiry(ctx, emp),
        ]);
        return [.. builtIn, .. CustomRuleChecks(ctx)];
    }

    /// <summary>Nur die Prüfungen, die eine einzelne Person betreffen: damit lässt sich ein möglicher Dienst vorab prüfen.</summary>
    public static IReadOnlyList<CheckResult> RunPersonRules(WeekContext ctx)
    {
        var emp = ctx.Employees.ToDictionary(e => e.Id);
        return ApplySettings(ctx.Config, [Consecutive(ctx, emp), HolidayWork(ctx, emp), PersonRules(ctx, emp), LateThenEarly(ctx, emp)]);
    }

    private static CheckResult Make(string key, string title, CheckSeverity bad, List<CheckItem> items) =>
        new(key, title, items.Count == 0 ? CheckSeverity.Ok : bad, items);

    private static string Hm(TimeOnly t) => t.ToString("HH\\:mm");

    /// <summary>Fasst aufeinanderfolgende Halbstunden mit Mangel zu Bereichen zusammen.</summary>
    private static (List<CheckItem> Items, int Slots) Ranges(WeekContext ctx, Func<int, int, bool> lacking,
        Func<int, int, int, string> text, string? skill = null)
    {
        var slots = SlotCoverage.Slots(ctx.Config);
        var items = new List<CheckItem>();
        var total = 0;
        for (var d = 0; d < 7; d++)
        {
            var prof = ctx.Config.ProfileFor(ctx.Monday.AddDays(d));
            if (prof.Closed || prof.MinStaff <= 0) continue;
            for (var i = 0; i < slots.Count; i++)
            {
                if (!prof.Contains(slots[i]) || !lacking(d, i)) continue;
                var from = i;
                total++;
                while (i + 1 < slots.Count && prof.Contains(slots[i + 1]) && lacking(d, i + 1)) { i++; total++; }
                var date = ctx.Monday.AddDays(d);
                items.Add(new CheckItem(null, date, text(d, from, i), new Gap(date, slots[from], slots[i].AddMinutes(30), skill)));
            }
        }
        return (items, total);
    }

    private static CheckResult Staffing(WeekContext ctx, Dictionary<int, Employee> emp)
    {
        var slots = SlotCoverage.Slots(ctx.Config);
        var counts = SlotCoverage.Count(ctx.Monday, ctx.Assignments, emp, ctx.Config);
        var (items, total) = Ranges(ctx,
            (d, i) => counts[d][i] < ctx.Config.ProfileFor(ctx.Monday.AddDays(d)).MinStaff,
            (d, from, to) =>
            {
                var worst = Enumerable.Range(from, to - from + 1).Min(i => counts[d][i]);
                return $"{Days[d]} {Hm(slots[from])}–{Hm(slots[to].AddMinutes(30))}: nur {worst} von {ctx.Config.ProfileFor(ctx.Monday.AddDays(d)).MinStaff}";
            });
        return new CheckResult("staffing", "Besetzung unter Minimum (Halbstd.)",
            total == 0 ? CheckSeverity.Ok : CheckSeverity.Error, items, total);
    }

    private static Skill? FindSkill(WeekContext ctx, string name) =>
        string.IsNullOrWhiteSpace(name) ? null : ctx.X.Skills.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static CheckResult Cash(WeekContext ctx)
    {
        var skill = FindSkill(ctx, ctx.Config.CashSkill);
        if (skill is null) return new CheckResult("cash", "Kasse unbesetzt (Halbstd.)", CheckSeverity.Ok, []);

        var slots = SlotCoverage.Slots(ctx.Config);
        var work = ctx.Assignments.Where(a => a.IsWork && ctx.X.Has(a.EmployeeId, skill.Id)).ToList();
        bool Lacks(int d, int i) => !work.Any(a => a.Date == ctx.Monday.AddDays(d) && SlotCoverage.Covers(a, slots[i]));

        var (items, total) = Ranges(ctx, Lacks,
            (d, from, to) => $"{Days[d]} {Hm(slots[from])}–{Hm(slots[to].AddMinutes(30))}: niemand mit „{skill.Name}“", skill.Name);
        return new CheckResult("cash", "Kasse unbesetzt (Halbstd.)", total == 0 ? CheckSeverity.Ok : CheckSeverity.Error, items, total);
    }

    private static CheckResult Closing(WeekContext ctx)
    {
        var skill = FindSkill(ctx, ctx.Config.CloseSkill);
        if (skill is null) return new CheckResult("close", "Abschluss fehlt (Tage)", CheckSeverity.Ok, []);

        var items = new List<CheckItem>();
        for (var d = 0; d < 7; d++)
        {
            var date = ctx.Monday.AddDays(d);
            var prof = ctx.Config.ProfileFor(date);
            if (prof.Closed || prof.MinStaff <= 0) continue;
            var covered = ctx.Assignments.Any(a => a.Date == date && a.IsWork && ctx.X.Has(a.EmployeeId, skill.Id)
                                                   && a.End!.Value >= prof.To && a.End.Value > a.Start!.Value);
            if (!covered)
                items.Add(new CheckItem(null, date, $"{Days[d]}: niemand mit „{skill.Name}“ bis Ladenschluss",
                    new Gap(date, ctx.Config.LateFrom < prof.To ? ctx.Config.LateFrom : prof.From, prof.To, skill.Name)));
        }
        return Make("close", "Abschluss fehlt (Tage)", CheckSeverity.Warning, items);
    }

    private static CheckResult Skills(WeekContext ctx)
    {
        var items = new List<CheckItem>();
        var special = new[] { ctx.Config.CashSkill, ctx.Config.CloseSkill };
        foreach (var skill in ctx.X.Skills.Where(s => s.MinPresent > 0 && !special.Contains(s.Name, StringComparer.OrdinalIgnoreCase)))
        {
            for (var d = 0; d < 7; d++)
            {
                var date = ctx.Monday.AddDays(d);
                var prof = ctx.Config.ProfileFor(date);
                if (prof.Closed || prof.MinStaff <= 0) continue;
                var n = ctx.Assignments.Where(a => a.Date == date && a.IsWork && ctx.X.Has(a.EmployeeId, skill.Id))
                    .Select(a => a.EmployeeId).Distinct().Count();
                if (n < skill.MinPresent)
                    items.Add(new CheckItem(null, date, $"{Days[d]}: „{skill.Name}“ nur {n} von {skill.MinPresent}",
                        new Gap(date, prof.From, prof.To, skill.Name)));
            }
        }
        return Make("skills", "Fähigkeit unter Minimum", CheckSeverity.Warning, items);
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

    private static CheckResult Wishes(WeekContext ctx, Dictionary<int, Employee> emp)
    {
        var items = new List<CheckItem>();
        var hard = false;
        foreach (var a in ctx.Assignments.Where(a => a.IsWork))
        {
            var v = WishRules.Evaluate(a.EmployeeId, a.Date, a.ToEntry(), ctx.Config, ctx.X.WishDays, ctx.X.WishDates);
            if (!v.Violated) continue;
            hard |= v.Hard is not null;
            items.Add(new CheckItem(a.EmployeeId, a.Date,
                $"{Name(emp, a.EmployeeId)}, {Days[a.Date.DayNumber - ctx.Monday.DayNumber]}: {v.Message}"));
        }
        return Make("wishes", "Wünsche verletzt", hard ? CheckSeverity.Error : CheckSeverity.Warning, items);
    }

    private static string Name(Dictionary<int, Employee> emp, int id) => emp.TryGetValue(id, out var e) ? e.DisplayName : "?";
}
