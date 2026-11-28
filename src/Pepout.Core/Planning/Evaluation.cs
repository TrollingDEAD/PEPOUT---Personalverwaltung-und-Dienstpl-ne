using Pepout.Core.Models;

namespace Pepout.Core.Planning;

public enum AccountLevel { Ok, Warning, Alert }

/// <param name="WeeksPlanned">Wochen mit mindestens einem Eintrag – nur diese zählen zum Konto.</param>
/// <param name="Recent">Abweichung (Ist − Soll) der letzten geplanten Wochen, älteste zuerst.</param>
public record AccountRow(Employee Employee, double Carry, double Ist, double Soll, double Balance,
    int WeeksPlanned, IReadOnlyList<double> Recent, AccountLevel Level);

public record ReductionAdvice(Employee Employee, double Balance, int WeeksLeft, double PerWeek, double FreeDays, string Text);

/// <summary>Stundenkonto je Person: Übertrag + Summe (Ist − Soll) über alle geplanten Wochen des Jahres.</summary>
public static class HourAccounts
{
    public static IReadOnlyList<AccountRow> Compute(IEnumerable<Employee> employees, IEnumerable<ShiftAssignment> yearAssignments,
        DateOnly today, BranchConfig cfg)
    {
        var byEmployee = yearAssignments.ToLookup(a => a.EmployeeId);
        var rows = new List<AccountRow>();
        foreach (var e in employees.Where(e => e.WeeklyHours > 0))
        {
            var weeks = byEmployee[e.Id]
                .Where(a => a.Date <= today.AddDays(6))
                .GroupBy(a => WeekMath.MondayOf(a.Date))
                .Where(g => g.Key <= today)
                .OrderBy(g => g.Key)
                .ToList();

            var diffs = weeks.Select(g => WeekHours.Calculate(g.Select(a => a.ToEntry()), e.WeeklyHours) - e.WeeklyHours).ToList();
            var ist = weeks.Sum(g => WeekHours.Calculate(g.Select(a => a.ToEntry()), e.WeeklyHours));
            var soll = weeks.Count * e.WeeklyHours;
            var balance = e.CarryHours + ist - soll;
            var level = Math.Abs(balance) >= cfg.AccountAlert ? AccountLevel.Alert
                      : Math.Abs(balance) >= cfg.AccountWarn ? AccountLevel.Warning : AccountLevel.Ok;
            rows.Add(new AccountRow(e, e.CarryHours, ist, soll, balance, weeks.Count, [.. diffs.TakeLast(4)], level));
        }
        return rows;
    }

    /// <summary>Empfehlung, wie ein auffälliges Konto bis Jahresende ausgeglichen wird.</summary>
    public static IReadOnlyList<ReductionAdvice> Advice(IEnumerable<AccountRow> rows, DateOnly today, BranchConfig cfg)
    {
        var yearEnd = new DateOnly(today.Year, 12, 31);
        var weeksLeft = Math.Max(1, (int)Math.Ceiling((yearEnd.DayNumber - today.DayNumber) / 7.0));
        var list = new List<ReductionAdvice>();
        foreach (var r in rows.Where(r => Math.Abs(r.Balance) >= cfg.AccountWarn).OrderByDescending(r => Math.Abs(r.Balance)))
        {
            var perDay = r.Employee.WeeklyHours / 5.0;
            var perWeek = r.Balance / weeksLeft;
            var days = r.Balance / perDay;
            var text = r.Balance > 0
                ? $"Plus {r.Balance:0.#} Std: bis Jahresende pro Woche ca. {perWeek:0.#} Std weniger einplanen – oder ca. {days:0.#} zusätzliche freie Tage."
                : $"Minus {-r.Balance:0.#} Std: bis Jahresende pro Woche ca. {-perWeek:0.#} Std mehr einplanen – oder ca. {-days:0.#} Tage nacharbeiten.";
            list.Add(new ReductionAdvice(r.Employee, r.Balance, weeksLeft, perWeek, days, text));
        }
        return list;
    }
}

/// <param name="FreeSundays">Bisher freie Sonntage dieses Jahres.</param>
public record FairnessRow(Employee Employee, int Early, int Late, int Saturdays, int Sundays,
    int FreeSundays, int RemainingSundays, bool SundaysAtRisk);

/// <summary>Verteilung unbeliebter Dienste (Früh, Spät, Wochenende) über einen Zeitraum.</summary>
public static class Fairness
{
    public static IReadOnlyList<FairnessRow> Compute(IEnumerable<Employee> employees, IEnumerable<ShiftAssignment> assignments,
        BranchConfig cfg, DateOnly from, DateOnly to, DateOnly today)
    {
        var work = assignments.Where(a => a.IsWork).ToLookup(a => a.EmployeeId);
        var yearStart = new DateOnly(today.Year, 1, 1);
        var yearEnd = new DateOnly(today.Year, 12, 31);
        var sundays = Enumerable.Range(0, yearEnd.DayNumber - yearStart.DayNumber + 1)
            .Select(i => yearStart.AddDays(i)).Where(d => d.DayOfWeek == DayOfWeek.Sunday).ToList();

        var rows = new List<FairnessRow>();
        foreach (var e in employees)
        {
            var mine = work[e.Id].ToList();
            var inRange = mine.Where(a => a.Date >= from && a.Date <= to).ToList();
            var early = inRange.Count(a => ShiftClassifier.Classify(a.ToEntry(), cfg) == ShiftClass.Early);
            var late = inRange.Count(a => ShiftClassifier.Classify(a.ToEntry(), cfg) == ShiftClass.Late);
            var sat = inRange.Count(a => a.Date.DayOfWeek == DayOfWeek.Saturday);
            var sun = inRange.Count(a => a.Date.DayOfWeek == DayOfWeek.Sunday);

            var workedSundays = mine.Where(a => a.Date.DayOfWeek == DayOfWeek.Sunday).Select(a => a.Date).ToHashSet();
            var past = sundays.Where(d => d <= today).ToList();
            var free = past.Count(d => !workedSundays.Contains(d));
            var remaining = sundays.Count - past.Count;
            rows.Add(new FairnessRow(e, early, late, sat, sun, free, remaining, free + remaining < cfg.MinFreeSundays));
        }
        return rows;
    }
}

/// <param name="Required">Benötigte Personenstunden laut Mindestbesetzung.</param>
/// <param name="Planned">Geplante Personenstunden (anwesende Verkaufskräfte).</param>
public record DemandDay(int Day, double Required, double Planned);

public record DemandSummary(IReadOnlyList<DemandDay> Days, double RequiredWeek, double PlannedWeek,
    double ContractHours, double Gap, double FullTimeEquivalents);

/// <summary>Personalbedarf: Mindestbesetzung gegen Plan und gegen Vertragsstunden.</summary>
public static class Demand
{
    public static DemandSummary Compute(DateOnly monday, IEnumerable<ShiftAssignment> assignments, IReadOnlyList<Employee> employees, BranchConfig cfg)
    {
        var slots = SlotCoverage.Slots(cfg);
        var emp = employees.ToDictionary(e => e.Id);
        var counts = SlotCoverage.Count(monday, assignments, emp, cfg);
        var days = Enumerable.Range(0, 7)
            .Select(d =>
            {
                var prof = cfg.ProfileFor(monday.AddDays(d));
                var open = prof.Closed ? 0 : slots.Count(s => prof.Contains(s));
                return new DemandDay(d, prof.MinStaff * open * 0.5, counts[d].Sum() * 0.5);
            })
            .ToList();
        var contract = employees.Where(e => e.Department is { CountsAsSales: true }).Sum(e => e.WeeklyHours);
        var required = days.Sum(d => d.Required);
        // Pausen und Abwesenheiten sind eingerechnet, wenn man die Soll-Stunden gegen den Bedarf stellt – hier bewusst ohne Abschlag.
        return new DemandSummary(days, required, days.Sum(d => d.Planned), contract, required - contract,
            (required - contract) / 40.0);
    }
}
