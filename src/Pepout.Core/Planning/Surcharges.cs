using Pepout.Core.Models;

namespace Pepout.Core.Planning;

/// <summary>Stunden und Zuschläge einer Person in einem Zeitraum.</summary>
public record PayLine(Employee Employee, double Hours, IReadOnlyDictionary<string, double> SurchargeHours, double BaseCost, double SurchargeCost)
{
    public double Cost => BaseCost + SurchargeCost;
}

public static class Surcharges
{
    /// <summary>Verteilt die Nettostunden eines Dienstes auf die Zuschlagsregeln. Die Pause wird anteilig abgezogen.</summary>
    public static Dictionary<string, double> Split(ShiftEntry entry, DateOnly date, BranchConfig cfg)
    {
        var result = cfg.Surcharges.ToDictionary(r => r.Name, _ => 0.0);
        if (!entry.HasTimes || cfg.Surcharges.Count == 0) return result;

        var gross = entry.Span.TotalHours;
        if (gross <= 0) return result;
        var net = entry.NetHours;
        var scale = net / gross;                                    // Pause anteilig abziehen
        var isHoliday = HolidayCalendar.For(date.Year, cfg.State).ContainsKey(date);
        var start = entry.Start!.Value.ToTimeSpan().TotalHours;
        var end = start + gross;                                    // kann über Mitternacht gehen (> 24)

        foreach (var rule in cfg.Surcharges)
        {
            double hours = rule.Kind switch
            {
                SurchargeKind.Sunday => date.DayOfWeek == DayOfWeek.Sunday ? gross : 0,
                SurchargeKind.Holiday => isHoliday ? gross : 0,
                _ => Overlap(start, end, rule.From.ToTimeSpan().TotalHours, EndOf(rule)),
            };
            result[rule.Name] = hours * scale;
        }
        return result;
    }

    // "bis 23:59" meint das Tagesende
    private static double EndOf(SurchargeRule r) => r.To <= r.From || r.To >= new TimeOnly(23, 59) ? (r.To >= new TimeOnly(23, 59) ? 24 : r.To.ToTimeSpan().TotalHours + 24) : r.To.ToTimeSpan().TotalHours;

    private static double Overlap(double s, double e, double from, double to)
    {
        double Part(double a, double b) => Math.Max(0, Math.Min(e, b) - Math.Max(s, a));
        return Part(from, to) + Part(from + 24, to + 24);           // zweiter Tag für Dienste über Mitternacht
    }

    /// <summary>Stunden, Zuschlagsstunden und Kosten je Person für die Einträge eines Zeitraums.</summary>
    public static IReadOnlyList<PayLine> Compute(IEnumerable<Employee> employees, IEnumerable<ShiftAssignment> assignments, BranchConfig cfg,
        Func<Employee, DateOnly, double>? rateAt = null)
    {
        var byEmployee = assignments.Where(a => a.IsWork).ToLookup(a => a.EmployeeId);
        var lines = new List<PayLine>();
        foreach (var e in employees)
        {
            double hours = 0, baseCost = 0, surchargeCost = 0;
            var buckets = cfg.Surcharges.ToDictionary(r => r.Name, _ => 0.0);
            foreach (var a in byEmployee[e.Id])
            {
                var entry = a.ToEntry();
                var h = entry.NetHours;
                var rate = rateAt?.Invoke(e, a.Date) ?? e.HourlyRate;
                hours += h;
                baseCost += h * rate;
                foreach (var (name, sh) in Split(entry, a.Date, cfg))
                {
                    buckets[name] += sh;
                    var pct = cfg.Surcharges.First(r => r.Name == name).Percent;
                    surchargeCost += sh * rate * pct / 100.0;
                }
            }
            lines.Add(new PayLine(e, hours, buckets, baseCost, surchargeCost));
        }
        return lines;
    }
}

/// <summary>Verdienstgrenze (z. B. Minijob): wie viel ist verdient, wie viel ist noch frei?</summary>
public record EarningsStatus(Employee Employee, double Earned, double Limit, double Projected)
{
    public bool HasLimit => Limit > 0;
    public double Remaining => Limit - Earned;
    public double Used => Limit <= 0 ? 0 : Earned / Limit;
    public bool Exceeded => HasLimit && Earned > Limit + 0.005;
    public bool ProjectedExceeded => HasLimit && Projected > Limit + 0.005;
}

public static class Earnings
{
    /// <summary>Verdienst im Monat (Ist) und Hochrechnung inklusive der noch geplanten Dienste. Ohne Stundenlohn kein Verdienst.</summary>
    public static IReadOnlyList<EarningsStatus> ForMonth(IEnumerable<Employee> employees, IReadOnlyList<ShiftAssignment> monthAssignments,
        BranchConfig cfg, DateOnly today, Func<Employee, DateOnly, double>? rateAt = null)
    {
        var list = new List<EarningsStatus>();
        foreach (var e in employees.Where(e => e.MonthlyEarningsLimit > 0 || e.HourlyRate > 0))
        {
            var mine = monthAssignments.Where(a => a.EmployeeId == e.Id).ToList();
            double Pay(IEnumerable<ShiftAssignment> items) => Surcharges.Compute([e], items, cfg, rateAt)[0].Cost;
            var earned = Pay(mine.Where(a => a.Date <= today));
            var projected = Pay(mine);
            list.Add(new EarningsStatus(e, earned, e.MonthlyEarningsLimit, projected));
        }
        return list;
    }
}
