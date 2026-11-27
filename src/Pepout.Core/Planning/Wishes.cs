using Pepout.Core.Models;

namespace Pepout.Core.Planning;

/// <param name="Hard">Geht gar nicht (nicht verfügbar, nur Früh/Spät verletzt).</param>
/// <param name="Soft">Wunsch wird nicht erfüllt, ist aber möglich.</param>
public record WishVerdict(string? Hard, string? Soft)
{
    public bool Violated => Hard is not null || Soft is not null;
    public string? Message => Hard ?? Soft;
}

public static class WishRules
{
    public static WishVerdict Evaluate(int employeeId, DateOnly date, ShiftEntry entry, BranchConfig config,
        IEnumerable<WishDay> days, IEnumerable<WishDate> dates)
    {
        var working = entry.HasTimes;
        if (!working && entry.Kind != AssignmentKind.Free) return new WishVerdict(null, null);

        // Einzeldaten haben Vorrang vor festen Wochentagen.
        var dated = dates.FirstOrDefault(w => w.EmployeeId == employeeId && date >= w.From && date <= w.To);
        if (dated is not null && working)
            return dated.Kind == WishDateKind.Unavailable
                ? new WishVerdict($"nicht verfügbar ({dated.From:dd.MM.}–{dated.To:dd.MM.})", null)
                : new WishVerdict(null, "wünscht frei");

        var wd = days.FirstOrDefault(w => w.EmployeeId == employeeId && w.Weekday == VacationRules.DayIndex(date));
        if (wd is null || !working) return new WishVerdict(null, null);

        var cls = ShiftClassifier.Classify(entry, config);
        return wd.Kind switch
        {
            WishKind.Unavailable => new WishVerdict("nicht verfügbar", null),
            WishKind.Free => new WishVerdict(null, "wünscht diesen Wochentag frei"),
            WishKind.OnlyEarly when cls != ShiftClass.Early => new WishVerdict("nur Frühschicht möglich", null),
            WishKind.OnlyLate when cls != ShiftClass.Late => new WishVerdict("nur Spätschicht möglich", null),
            _ => new WishVerdict(null, null),
        };
    }
}
