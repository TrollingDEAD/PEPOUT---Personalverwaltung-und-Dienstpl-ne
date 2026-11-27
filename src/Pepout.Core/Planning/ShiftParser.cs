using System.Text.RegularExpressions;
using Pepout.Core.Models;

namespace Pepout.Core.Planning;

/// <summary>Wandelt Tastatureingaben im Plan in Einträge um und zurück.</summary>
public static partial class ShiftParser
{
    private static readonly Dictionary<string, AssignmentKind> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["frei"] = AssignmentKind.Free, ["gz"] = AssignmentKind.Free, ["gleitzeit"] = AssignmentKind.Free,
        ["frei / gleitzeit"] = AssignmentKind.Free,
        ["u"] = AssignmentKind.Vacation, ["urlaub"] = AssignmentKind.Vacation,
        ["k"] = AssignmentKind.Sick, ["krank"] = AssignmentKind.Sick,
        ["s"] = AssignmentKind.School, ["schule"] = AssignmentKind.School,
        ["sem"] = AssignmentKind.Seminar, ["seminar"] = AssignmentKind.Seminar,
        ["d"] = AssignmentKind.Through, ["durch"] = AssignmentKind.Through,
    };

    [GeneratedRegex(@"^(\d{1,2}):?(\d{2})?\s*[-–]\s*(\d{1,2}):?(\d{2})?(?:\s*[,/]\s*(\d{1,3}))?$")]
    private static partial Regex TimeRange();

    /// <summary>Erlaubt: Vorlagen-Kürzel ("1"), Status ("u"), Zeiten ("9:30-18:00", "930-1800,45"). Leer/"--" = nicht geplant.</summary>
    public static ShiftEntry? Parse(string? input, IEnumerable<ShiftType> templates)
    {
        var text = (input ?? "").Trim();
        if (text is "" or "--" or "-- : --") return ShiftEntry.Unplanned;
        if (Keywords.TryGetValue(text, out var kind)) return new ShiftEntry(kind);

        var t = templates.FirstOrDefault(x => string.Equals(x.Code, text, StringComparison.OrdinalIgnoreCase));
        if (t is not null) return new ShiftEntry(AssignmentKind.Work, t.Start, t.End, t.BreakMinutes);

        var m = TimeRange().Match(text);
        if (!m.Success) return null;
        if (!TryTime(m.Groups[1].Value, m.Groups[2].Value, out var start) ||
            !TryTime(m.Groups[3].Value, m.Groups[4].Value, out var end) || start == end) return null;

        var span = end > start ? end - start : TimeSpan.FromHours(24) - (start - end);
        var brk = m.Groups[5].Success ? int.Parse(m.Groups[5].Value) : (span > TimeSpan.FromHours(6) ? 30 : 0);
        return new ShiftEntry(AssignmentKind.Work, start, end, brk);
    }

    private static bool TryTime(string h, string min, out TimeOnly time)
    {
        time = default;
        var hh = int.Parse(h);
        var mm = min == "" ? 0 : int.Parse(min);
        if (hh > 23 || mm > 59) return false;
        time = new TimeOnly(hh, mm);
        return true;
    }

    public static string Format(ShiftEntry e) => e.Kind switch
    {
        AssignmentKind.Work when e.Start is { } s && e.End is { } en => $"{s:HH\\:mm}–{en:HH\\:mm}",
        AssignmentKind.Free => "FREI / GLEITZEIT",
        AssignmentKind.Vacation => "URLAUB",
        AssignmentKind.Sick => "KRANK",
        AssignmentKind.School => "SCHULE",
        AssignmentKind.Seminar => "SEMINAR",
        AssignmentKind.Through => "DURCH",
        _ => "",
    };
}
