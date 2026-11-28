using Pepout.Core.Models;

namespace Pepout.Core.Planning;

/// <param name="Counted">Tage, die vom Urlaubsanspruch abgehen (Verkaufstage ohne Feiertage).</param>
public record RequestCheck(
    IReadOnlyList<DateOnly> Counted,
    string? BlockMessage,
    IReadOnlyList<DateOnly> OverLimit,
    int RestAfter)
{
    public int Days => Counted.Count;
    public bool HasProblems => BlockMessage is not null || OverLimit.Count > 0 || RestAfter < 0;

    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (BlockMessage is not null) parts.Add($"Sperre: {BlockMessage}");
            if (OverLimit.Count > 0) parts.Add($"Limit überschritten am {string.Join(", ", OverLimit.Select(d => d.ToString("dd.MM.")))}");
            if (RestAfter < 0) parts.Add($"Resturlaub reicht nicht ({RestAfter} Tage)");
            return parts.Count == 0 ? "in Ordnung" : string.Join(" · ", parts);
        }
    }
}

public static class VacationRules
{
    public static int DayIndex(DateOnly d) => ((int)d.DayOfWeek + 6) % 7;

    public static bool IsSalesDay(DateOnly d, BranchConfig c) => c.SalesDays[DayIndex(d)];

    /// <summary>Tage eines Zeitraums, die als Urlaub zählen: Verkaufstage ohne Feiertage.</summary>
    public static List<DateOnly> CountedDays(DateOnly from, DateOnly to, BranchConfig c)
    {
        var result = new List<DateOnly>();
        var holidays = new Dictionary<int, IReadOnlyDictionary<DateOnly, string>>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            if (c.DayOverrides.Any(o => o.Date == d && o.Closed)) continue;
            if (!IsSalesDay(d, c)) continue;
            if (!holidays.TryGetValue(d.Year, out var h)) holidays[d.Year] = h = HolidayCalendar.For(d.Year, c.State);
            if (h.ContainsKey(d)) continue;
            result.Add(d);
        }
        return result;
    }

    public static bool BlockApplies(VacationBlock block, Employee emp, string? departmentName)
    {
        var t = (block.Target ?? "").Trim();
        if (t.Equals("ALLE", StringComparison.OrdinalIgnoreCase)) return true;
        if (departmentName is not null && t.Equals(departmentName, StringComparison.OrdinalIgnoreCase)) return true;
        return t.Equals(emp.DisplayName, StringComparison.OrdinalIgnoreCase) ||
               t.Equals(emp.LastName, StringComparison.OrdinalIgnoreCase) ||
               t.Equals(emp.FullName, StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="otherVacations">Urlaubseinträge ANDERER Personen im Zeitraum (Plan-Einträge).</param>
    /// <param name="ownVacationDaysThisYear">Bereits eingetragene Urlaubstage dieser Person im Jahr – ohne die Tage dieses Antrags.</param>
    public static RequestCheck Check(VacationRequest request, Employee emp, string? departmentName,
        IEnumerable<VacationBlock> blocks, IEnumerable<ShiftAssignment> otherVacations, int ownVacationDaysThisYear, BranchConfig c)
    {
        var counted = CountedDays(request.From, request.To, c);

        string? blockMessage = null;
        foreach (var b in blocks.Where(b => BlockApplies(b, emp, departmentName)))
        {
            var hit = counted.FirstOrDefault(d => d >= b.From && d <= b.To);
            if (hit == default) continue;
            blockMessage = $"{b.From:dd.MM.}–{b.To:dd.MM.}" + (string.IsNullOrWhiteSpace(b.Reason) ? "" : $" ({b.Reason})");
            break;
        }

        var perDay = otherVacations.Where(a => a.Kind == AssignmentKind.Vacation && a.EmployeeId != emp.Id)
            .GroupBy(a => a.Date).ToDictionary(g => g.Key, g => g.Count());
        var over = counted.Where(d => perDay.GetValueOrDefault(d) + 1 > c.MaxVacationParallel).ToList();

        return new RequestCheck(counted, blockMessage, over, emp.VacationDays - ownVacationDaysThisYear - counted.Count);
    }
}
