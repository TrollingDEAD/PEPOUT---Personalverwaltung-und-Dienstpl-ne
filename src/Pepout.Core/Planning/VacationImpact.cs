using Pepout.Core.Models;

namespace Pepout.Core.Planning;

public record ImpactIssue(DateOnly Date, string Text, CheckSeverity Severity);

/// <summary>Auswirkung eines Urlaubs auf die Besetzung: wer wäre an den Urlaubstagen noch verfügbar?</summary>
public record VacationImpact(IReadOnlyList<ImpactIssue> Issues)
{
    public bool HasErrors => Issues.Any(i => i.Severity == CheckSeverity.Error);
    public bool HasWarnings => Issues.Any(i => i.Severity == CheckSeverity.Warning);
    public bool IsClear => Issues.Count == 0;
    public CheckSeverity Worst => HasErrors ? CheckSeverity.Error : HasWarnings ? CheckSeverity.Warning : CheckSeverity.Ok;

    /// <summary>Gleiche Meldungen an aufeinanderfolgenden Tagen werden zusammengefasst: "Mo 03.–Fr 07.: Nur 2 Verkaufskräfte verfügbar".</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            var result = new List<string>();
            foreach (var g in Issues.GroupBy(i => (i.Text, i.Severity)).OrderBy(g => g.Min(i => i.Date)))
            {
                var dates = g.Select(i => i.Date).OrderBy(d => d).ToList();
                var runs = new List<(DateOnly From, DateOnly To)>();
                foreach (var d in dates)
                {
                    if (runs.Count > 0 && d.DayNumber - runs[^1].To.DayNumber <= 3 && IsContiguousSales(runs[^1].To, d)) runs[^1] = (runs[^1].From, d);
                    else runs.Add((d, d));
                }
                var span = string.Join(", ", runs.Select(r => r.From == r.To ? $"{r.From:ddd dd.MM.}" : $"{r.From:ddd dd.MM.}–{r.To:ddd dd.MM.}"));
                result.Add($"{span}: {g.Key.Text}");
            }
            return result;
        }
    }

    // Wochenende dazwischen unterbricht keine Reihe (z. B. Fr und Mo).
    private static bool IsContiguousSales(DateOnly a, DateOnly b) => b.DayNumber - a.DayNumber == 1 || (b.DayNumber - a.DayNumber <= 3 && b.DayOfWeek == DayOfWeek.Monday);
}

public static class VacationImpactAnalyzer
{
    private static readonly HashSet<AssignmentKind> Away = [AssignmentKind.Vacation, AssignmentKind.Sick, AssignmentKind.School, AssignmentKind.Seminar];

    /// <param name="days">Zu prüfende Urlaubstage (nur Verkaufstage).</param>
    /// <param name="requester">Person, die Urlaub möchte.</param>
    /// <param name="staff">Alle aktiven Mitarbeiter der Filiale.</param>
    /// <param name="assignments">Pläne im betroffenen Zeitraum (mit bereits genehmigtem Urlaub und Krankheit).</param>
    public static VacationImpact Analyze(IEnumerable<DateOnly> days, Employee requester, IReadOnlyList<Employee> staff,
        IReadOnlyList<ShiftAssignment> assignments, WeekExtras extras, BranchConfig cfg)
    {
        var issues = new List<ImpactIssue>();
        var cash = Find(extras, cfg.CashSkill);
        var close = Find(extras, cfg.CloseSkill);
        var others = extras.Skills.Where(s => s.MinPresent > 0 && s != cash && s != close).ToList();

        foreach (var date in days.Distinct().OrderBy(d => d))
        {
            var dayIndex = VacationRules.DayIndex(date);
            var prof = cfg.ProfileFor(date);
            if (prof.Closed) continue;
            var min = prof.MinStaff;
            var away = assignments.Where(a => a.Date == date && Away.Contains(a.Kind)).Select(a => a.EmployeeId).ToHashSet();

            bool Available(Employee e) =>
                e.Id != requester.Id && !away.Contains(e.Id) && !Unavailable(e, date, dayIndex, extras);

            var available = staff.Where(e => e.Department is { CountsAsSales: true } && Available(e)).ToList();

            if (min > 0)
            {
                if (available.Count < min)
                    issues.Add(new ImpactIssue(date, $"nur {available.Count} Verkaufskräfte verfügbar, Minimum {min}", CheckSeverity.Error));
                else if (available.Count < min * 2)
                    issues.Add(new ImpactIssue(date, $"knapp: {available.Count} Verkaufskräfte für Früh und Spät (Minimum {min} je Schicht)", CheckSeverity.Warning));
            }

            if (min <= 0) continue;   // Ruhetag: keine Fähigkeitsprüfung

            if (cash is not null)
            {
                var n = available.Count(e => extras.Has(e.Id, cash.Id));
                if (n == 0) issues.Add(new ImpactIssue(date, $"niemand mit „{cash.Name}“ verfügbar", CheckSeverity.Error));
                else if (n == 1) issues.Add(new ImpactIssue(date, $"nur 1 Person mit „{cash.Name}“ verfügbar", CheckSeverity.Warning));
            }
            if (close is not null && close != cash)
            {
                var n = available.Count(e => extras.Has(e.Id, close.Id));
                if (n == 0) issues.Add(new ImpactIssue(date, $"niemand mit „{close.Name}“ verfügbar", CheckSeverity.Error));
            }
            foreach (var skill in others)
            {
                var n = staff.Count(e => Available(e) && extras.Has(e.Id, skill.Id));
                if (n < skill.MinPresent) issues.Add(new ImpactIssue(date, $"„{skill.Name}“ nur {n} von {skill.MinPresent}", CheckSeverity.Warning));
            }
        }
        return new VacationImpact(issues);
    }

    private static Skill? Find(WeekExtras extras, string name) =>
        string.IsNullOrWhiteSpace(name) ? null : extras.Skills.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static bool Unavailable(Employee e, DateOnly date, int dayIndex, WeekExtras extras) =>
        extras.WishDates.Any(w => w.EmployeeId == e.Id && w.Kind == WishDateKind.Unavailable && date >= w.From && date <= w.To)
        || extras.WishDays.Any(w => w.EmployeeId == e.Id && w.Weekday == dayIndex && w.Kind == WishKind.Unavailable);

    /// <summary>Verschiebt den Zeitraum um ganze Wochen und liefert die Starttermine, die laut <paramref name="evaluate"/> besser abschneiden.</summary>
    public static IReadOnlyList<(DateOnly From, DateOnly To)> Alternatives(DateOnly from, DateOnly to, Func<DateOnly, DateOnly, int> problemScore,
        int currentScore, DateOnly today, int maxWeeks = 6, int take = 3)
    {
        var found = new List<(DateOnly From, DateOnly To, int Score, int Distance)>();
        for (var w = 1; w <= maxWeeks; w++)
            foreach (var sign in new[] { 1, -1 })
            {
                var shift = 7 * w * sign;
                var f = from.AddDays(shift);
                var t = to.AddDays(shift);
                if (f <= today) continue;
                var score = problemScore(f, t);
                if (score < currentScore) found.Add((f, t, score, w));
            }
        return [.. found.OrderBy(x => x.Score).ThenBy(x => x.Distance).Take(take).Select(x => (x.From, x.To))];
    }
}
