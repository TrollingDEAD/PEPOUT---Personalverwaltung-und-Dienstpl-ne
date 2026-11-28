using Pepout.Core.Models;

namespace Pepout.Core.Planning;

/// <summary>Zusätzliche Standardregeln, Personenregeln und selbst definierte Regeln des Wochen-Checks.</summary>
public static partial class WeekChecker
{
    /// <summary>Wendet die Filial-Einstellungen an: ausgeschaltete Prüfungen entfallen, die Schwere kann umgestellt sein.</summary>
    private static List<CheckResult> ApplySettings(BranchConfig config, IEnumerable<CheckResult> results)
    {
        var list = new List<CheckResult>();
        foreach (var r in results)
        {
            if (!config.CheckSettings.TryGetValue(r.Key, out var s)) { list.Add(r); continue; }
            if (!s.Enabled) continue;
            list.Add(s.Strict is { } strict && r.Severity != CheckSeverity.Ok
                ? r with { Severity = strict ? CheckSeverity.Error : CheckSeverity.Warning }
                : r);
        }
        return list;
    }

    private static bool Works(ShiftAssignment a) => a.IsWork;

    /// <summary>Zu viele Arbeitstage am Stück, auch über den Wochenwechsel hinweg.</summary>
    private static CheckResult Consecutive(WeekContext ctx, Dictionary<int, Employee> emp)
    {
        var items = new List<CheckItem>();
        foreach (var e in ctx.Employees)
        {
            var limit = ctx.Config.RuleFor(e.Id) is { MaxConsecutiveDays: > 0 } r ? r.MaxConsecutiveDays : ctx.Config.MaxConsecutiveDays;
            if (limit <= 0) continue;

            var worked = ctx.Prior.Concat(ctx.Assignments).Where(a => a.EmployeeId == e.Id && Works(a)).Select(a => a.Date).ToHashSet();
            var end = ctx.Monday.AddDays(6);
            var run = 0;
            var reported = false;
            for (var day = ctx.Monday.AddDays(-7); day <= end; day = day.AddDays(1))
            {
                if (!worked.Contains(day)) { run = 0; reported = false; continue; }
                run++;
                if (run > limit && !reported && day >= ctx.Monday)
                {
                    reported = true;
                    items.Add(new CheckItem(e.Id, day, $"{e.DisplayName}, {Days[day.DayNumber - ctx.Monday.DayNumber]}: {run}. Arbeitstag in Folge (erlaubt {limit})"));
                }
            }
        }
        return Make("consecutive", "Zu viele Tage am Stück", CheckSeverity.Warning, items);
    }

    /// <summary>Spätdienst und am nächsten Tag Frühdienst: rechtlich oft erlaubt, aber für viele eine Zumutung.</summary>
    private static CheckResult LateThenEarly(WeekContext ctx, Dictionary<int, Employee> emp)
    {
        var items = new List<CheckItem>();
        var all = ctx.Prior.Concat(ctx.Assignments).Where(a => a.IsWork && a.ToEntry().Kind == AssignmentKind.Work).ToList();
        foreach (var a in ctx.Assignments.Where(a => a.IsWork && a.ToEntry().Kind == AssignmentKind.Work))
        {
            if (ShiftClassifier.Classify(a.ToEntry(), ctx.Config) != ShiftClass.Early) continue;
            var before = all.FirstOrDefault(p => p.EmployeeId == a.EmployeeId && p.Date == a.Date.AddDays(-1));
            if (before is null || ShiftClassifier.Classify(before.ToEntry(), ctx.Config) != ShiftClass.Late) continue;
            items.Add(new CheckItem(a.EmployeeId, a.Date,
                $"{Name(emp, a.EmployeeId)}, {Days[a.Date.DayNumber - ctx.Monday.DayNumber]}: Früh direkt nach Spät am Vortag"));
        }
        return Make("sequence", "Spät gefolgt von Früh", CheckSeverity.Warning, items);
    }

    /// <summary>Abgelaufene oder diese Woche ablaufende Qualifikationen.</summary>
    private static CheckResult Expiry(WeekContext ctx, Dictionary<int, Employee> emp)
    {
        var items = new List<CheckItem>();
        var end = ctx.Monday.AddDays(6);
        foreach (var x in ctx.X.Expiring.Where(x => emp.ContainsKey(x.EmployeeId) && x.On <= end))
        {
            var skill = ctx.X.Skills.FirstOrDefault(s => s.Id == x.SkillId)?.Name ?? "Qualifikation";
            var text = x.On < ctx.Monday
                ? $"{emp[x.EmployeeId].DisplayName}: „{skill}“ abgelaufen seit {x.On:dd.MM.yyyy}"
                : $"{emp[x.EmployeeId].DisplayName}: „{skill}“ läuft am {x.On:dd.MM.yyyy} ab";
            items.Add(new CheckItem(x.EmployeeId, null, text));
        }
        return Make("expiry", "Qualifikation abgelaufen", CheckSeverity.Warning, items);
    }

    /// <summary>Arbeit an gesetzlichen Feiertagen.</summary>
    private static CheckResult HolidayWork(WeekContext ctx, Dictionary<int, Employee> emp)
    {
        var holidays = HolidayCalendar.For(ctx.Monday.Year, ctx.Config.State)
            .Concat(ctx.Monday.AddDays(6).Year != ctx.Monday.Year ? HolidayCalendar.For(ctx.Monday.AddDays(6).Year, ctx.Config.State) : [])
            .GroupBy(k => k.Key).ToDictionary(g => g.Key, g => g.First().Value);
        var items = ctx.Assignments.Where(a => Works(a) && holidays.ContainsKey(a.Date) && ctx.Config.ProfileFor(a.Date).Closed)
            .Select(a => new CheckItem(a.EmployeeId, a.Date,
                $"{Name(emp, a.EmployeeId)}, {Days[a.Date.DayNumber - ctx.Monday.DayNumber]}: arbeitet am Feiertag ({holidays[a.Date]})"))
            .ToList();
        return Make("holiday", "Arbeit an Feiertagen", CheckSeverity.Warning, items);
    }

    /// <summary>Auszubildende sollen nie ohne eine ausgebildete Verkaufskraft im Laden stehen.</summary>
    private static CheckResult TraineeAlone(WeekContext ctx)
    {
        if (!ctx.Employees.Any(e => e.IsTrainee)) return new CheckResult("trainee", "Azubi allein im Laden", CheckSeverity.Ok, []);

        var slots = SlotCoverage.Slots(ctx.Config);
        var emp = ctx.Employees.ToDictionary(e => e.Id);
        var trainees = SlotCoverage.Count(ctx.Monday, ctx.Assignments, emp, ctx.Config, e => e.IsTrainee);
        var others = SlotCoverage.Count(ctx.Monday, ctx.Assignments, emp, ctx.Config, e => !e.IsTrainee && e.Department is { CountsAsSales: true });
        var (items, total) = Ranges(ctx,
            (d, i) => trainees[d][i] > 0 && others[d][i] == 0,
            (d, from, to) => $"{Days[d]} {Hm(slots[from])}–{Hm(slots[to].AddMinutes(30))}: Azubi ohne ausgebildete Verkaufskraft");
        return new CheckResult("trainee", "Azubi allein im Laden", total == 0 ? CheckSeverity.Ok : CheckSeverity.Warning, items, total);
    }

    /// <summary>Verbindliche Personenregeln: feste freie Tage, kein Früh/Spät, Tages- und Wochengrenzen.</summary>
    private static CheckResult PersonRules(WeekContext ctx, Dictionary<int, Employee> emp)
    {
        var items = new List<CheckItem>();
        foreach (var rule in ctx.Config.PersonRules)
        {
            if (!emp.TryGetValue(rule.EmployeeId, out var e) || rule.IsEmpty) continue;
            var own = ctx.Assignments.Where(a => a.EmployeeId == e.Id).ToList();

            foreach (var a in own.Where(Works))
            {
                var d = a.Date.DayNumber - ctx.Monday.DayNumber;
                var entry = a.ToEntry();
                var cls = ShiftClassifier.Classify(entry, ctx.Config);

                if (rule.FreeDays.Length == 7 && rule.FreeDays[d])
                    items.Add(new CheckItem(e.Id, a.Date, $"{e.DisplayName}, {Days[d]}: fester freier Tag"));
                if (rule.NoEarly && (cls == ShiftClass.Early || entry.Kind == AssignmentKind.Through))
                    items.Add(new CheckItem(e.Id, a.Date, $"{e.DisplayName}, {Days[d]}: darf keine Frühschicht"));
                if (rule.NoLate && (cls == ShiftClass.Late || entry.Kind == AssignmentKind.Through))
                    items.Add(new CheckItem(e.Id, a.Date, $"{e.DisplayName}, {Days[d]}: darf keine Spätschicht"));
                if (rule.MaxHoursPerDay > 0 && entry.NetHours > rule.MaxHoursPerDay + 0.001)
                    items.Add(new CheckItem(e.Id, a.Date, $"{e.DisplayName}, {Days[d]}: {entry.NetHours:0.#} Std, erlaubt {rule.MaxHoursPerDay:0.#}"));
            }

            var workDays = own.Count(Works);
            if (rule.MaxDaysPerWeek > 0 && workDays > rule.MaxDaysPerWeek)
                items.Add(new CheckItem(e.Id, null, $"{e.DisplayName}: {workDays} Arbeitstage, erlaubt {rule.MaxDaysPerWeek}"));

            if (rule.MinWeekHours > 0 || rule.MaxWeekHours > 0)
            {
                var hours = WeekHours.Calculate(own.Select(a => a.ToEntry()), e.WeeklyHours);
                if (rule.MaxWeekHours > 0 && hours > rule.MaxWeekHours + 0.001)
                    items.Add(new CheckItem(e.Id, null, $"{e.DisplayName}: {hours:0.#} Std, höchstens {rule.MaxWeekHours:0.#}"));
                if (rule.MinWeekHours > 0 && hours + 0.001 < rule.MinWeekHours && own.Count > 0)
                    items.Add(new CheckItem(e.Id, null, $"{e.DisplayName}: {hours:0.#} Std, mindestens {rule.MinWeekHours:0.#}"));
            }
        }
        return Make("person", "Personenregeln verletzt", CheckSeverity.Error, items);
    }

    private static CheckResult MaxAbsentCheck(WeekContext ctx, CustomRule rule, string key, string title, CheckSeverity severity)
    {
        var away = new[] { AssignmentKind.Vacation, AssignmentKind.Sick, AssignmentKind.School, AssignmentKind.Seminar, AssignmentKind.Free };
        var scope = ctx.Employees.Where(e => string.IsNullOrWhiteSpace(rule.Department)
            || string.Equals(e.Department?.Name, rule.Department, StringComparison.OrdinalIgnoreCase)).Select(e => e.Id).ToHashSet();
        var items = new List<CheckItem>();
        for (var d = 0; d < 7; d++)
        {
            if (rule.Days.Length != 7 || !rule.Days[d]) continue;
            var date = ctx.Monday.AddDays(d);
            var n = ctx.Assignments.Count(a => a.Date == date && scope.Contains(a.EmployeeId) && away.Contains(a.Kind));
            if (n > rule.Count)
                items.Add(new CheckItem(null, date, $"{Days[d]}: {n} gleichzeitig abwesend{(string.IsNullOrWhiteSpace(rule.Department) ? "" : $" ({rule.Department})")}, erlaubt {rule.Count}"));
        }
        return new CheckResult(key, title, items.Count == 0 ? CheckSeverity.Ok : severity, items);
    }

    /// <summary>Ein Prüfpunkt je selbst definierter Regel.</summary>
    private static IEnumerable<CheckResult> CustomRuleChecks(WeekContext ctx)
    {
        var slots = SlotCoverage.Slots(ctx.Config);
        var emp = ctx.Employees.ToDictionary(e => e.Id);

        foreach (var rule in ctx.Config.CustomRules.Where(r => r.Enabled))
        {
            var key = "rule:" + rule.Id;
            var title = string.IsNullOrWhiteSpace(rule.Name) ? "Eigene Regel" : rule.Name;
            var severity = rule.Strict ? CheckSeverity.Error : CheckSeverity.Warning;

            if (rule.Type == CustomRuleType.MaxAbsent)
            {
                yield return MaxAbsentCheck(ctx, rule, key, title, severity);
                continue;
            }

            Skill? skill = null;
            if (rule.Type == CustomRuleType.MinSkill)
            {
                skill = ctx.X.Skills.FirstOrDefault(s => s.Name.Equals(rule.Skill, StringComparison.OrdinalIgnoreCase));
                if (skill is null)
                {
                    yield return new CheckResult(key, title, CheckSeverity.Warning,
                        [new CheckItem(null, null, $"Fähigkeit „{rule.Skill}“ gibt es nicht – Regel kann nicht geprüft werden.")]);
                    continue;
                }
            }

            var work = ctx.Assignments.Where(a => a.IsWork).ToList();
            bool Counts(ShiftAssignment a) => emp.TryGetValue(a.EmployeeId, out var e)
                && (rule.Type == CustomRuleType.MinSkill ? ctx.X.Has(e.Id, skill!.Id) : e.Department is { CountsAsSales: true });

            int PresentAt(DateOnly date, TimeOnly slot) =>
                work.Where(a => a.Date == date && Counts(a) && SlotCoverage.Covers(a, slot)).Select(a => a.EmployeeId).Distinct().Count();

            var items = new List<CheckItem>();
            var total = 0;
            for (var d = 0; d < 7; d++)
            {
                if (rule.Days.Length != 7 || !rule.Days[d]) continue;
                var date = ctx.Monday.AddDays(d);
                var profile = ctx.Config.ProfileFor(date);
                if (profile.Closed && profile.Label is not null) continue;   // Feiertag oder eingetragener Schließtag
                var window = Enumerable.Range(0, slots.Count).Where(i => slots[i] >= rule.From && slots[i] < rule.To).ToList();
                for (var k = 0; k < window.Count; k++)
                {
                    var i = window[k];
                    if (PresentAt(date, slots[i]) >= rule.Count) continue;
                    var from = i;
                    var worst = PresentAt(date, slots[i]);
                    total++;
                    while (k + 1 < window.Count && PresentAt(date, slots[window[k + 1]]) < rule.Count)
                    {
                        k++;
                        total++;
                        worst = Math.Min(worst, PresentAt(date, slots[window[k]]));
                    }
                    var last = window[k];
                    items.Add(new CheckItem(null, date,
                        $"{Days[d]} {Hm(slots[from])}–{Hm(slots[last].AddMinutes(30))}: nur {worst} von {rule.Count}" + (skill is null ? "" : $" mit „{skill.Name}“"),
                        new Gap(date, slots[from], slots[last].AddMinutes(30), skill?.Name)));
                }
            }
            yield return new CheckResult(key, title, total == 0 ? CheckSeverity.Ok : severity, items, total);
        }
    }
}
