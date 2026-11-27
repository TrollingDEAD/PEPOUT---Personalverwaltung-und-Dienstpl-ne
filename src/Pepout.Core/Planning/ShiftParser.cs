using System.Text.RegularExpressions;
using Pepout.Core.Models;

namespace Pepout.Core.Planning;

/// <summary>Wandelt Tastatureingaben im Plan in Einträge um und zurück.</summary>
public static partial class ShiftParser
{
    /// <summary>"Durch": Arbeit über die gesamte Öffnungszeit (Standardzeiten).</summary>
    public static readonly TimeOnly ThroughStart = new(9, 30), ThroughEnd = new(20, 0);

    public static ShiftEntry Through() =>
        new(AssignmentKind.Through, ThroughStart, ThroughEnd, BreakRules.Default(ThroughEnd - ThroughStart));

    private static readonly Dictionary<string, AssignmentKind> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["frei"] = AssignmentKind.Free, ["gz"] = AssignmentKind.Free, ["gleitzeit"] = AssignmentKind.Free,
        ["frei / gleitzeit"] = AssignmentKind.Free,
        ["u"] = AssignmentKind.Vacation, ["urlaub"] = AssignmentKind.Vacation,
        ["k"] = AssignmentKind.Sick, ["krank"] = AssignmentKind.Sick,
        ["s"] = AssignmentKind.School, ["schule"] = AssignmentKind.School,
        ["sem"] = AssignmentKind.Seminar, ["seminar"] = AssignmentKind.Seminar,
    };

    [GeneratedRegex(@"^(\d{1,2}):?(\d{2})?\s*[-–]\s*(\d{1,2}):?(\d{2})?(?:\s*[,/]\s*(\d{1,3}))?$")]
    private static partial Regex TimeRange();

    /// <summary>Erlaubt: Vorlagen-Kürzel ("1"), Status ("u"), "d" für Durch, Zeiten ("9:30-18:00", "930-1800,45"). Leer/"--" = nicht geplant.</summary>
    public static ShiftEntry? Parse(string? input, IEnumerable<ShiftType> templates)
    {
        var text = (input ?? "").Trim();
        if (text is "" or "--" or "-- : --") return ShiftEntry.Unplanned;
        if (text.Equals("d", StringComparison.OrdinalIgnoreCase) || text.Equals("durch", StringComparison.OrdinalIgnoreCase))
            return Through();
        if (Keywords.TryGetValue(text, out var kind)) return new ShiftEntry(kind);

        var t = templates.FirstOrDefault(x => string.Equals(x.Code, text, StringComparison.OrdinalIgnoreCase));
        if (t is not null) return new ShiftEntry(AssignmentKind.Work, t.Start, t.End, t.BreakMinutes);

        var m = TimeRange().Match(text);
        if (!m.Success) return null;
        if (!TryTime(m.Groups[1].Value, m.Groups[2].Value, out var start) ||
            !TryTime(m.Groups[3].Value, m.Groups[4].Value, out var end) || start == end) return null;

        var span = end > start ? end - start : TimeSpan.FromHours(24) - (start - end);
        var brk = m.Groups[5].Success ? int.Parse(m.Groups[5].Value) : BreakRules.Default(span);
        return new ShiftEntry(AssignmentKind.Work, start, end, brk);
    }

    public static bool TryParseClock(string? text, out TimeOnly time)
    {
        time = default;
        var m = Clock().Match((text ?? "").Trim());
        return m.Success && TryTime(m.Groups[1].Value, m.Groups[2].Value, out time);
    }

    [GeneratedRegex(@"^(\d{1,2}):(\d{2})(?::\d{2})?$")]
    private static partial Regex Clock();

    private static bool TryTime(string h, string min, out TimeOnly time)
    {
        time = default;
        var hh = int.Parse(h);
        var mm = min == "" ? 0 : int.Parse(min);
        if (hh > 23 || mm > 59) return false;
        time = new TimeOnly(hh, mm);
        return true;
    }

    /// <summary>Anzeige im Bearbeitungsraster.</summary>
    public static string Format(ShiftEntry e) => e.Kind switch
    {
        AssignmentKind.Work when e.HasTimes => $"{e.Start:HH\\:mm}–{e.End:HH\\:mm}",
        AssignmentKind.Through => "DURCH",
        AssignmentKind.Free => "FREI / GLEITZEIT",
        AssignmentKind.Vacation => "URLAUB",
        AssignmentKind.Sick => "KRANK",
        AssignmentKind.School => "SCHULE",
        AssignmentKind.Seminar => "SEMINAR",
        _ => "",
    };

    /// <summary>Anzeige im Aushang (Druck): nur Zeiten bzw. kurze Wörter.</summary>
    public static string FormatPosting(ShiftEntry e) => e.Kind switch
    {
        AssignmentKind.Work or AssignmentKind.Through when e.HasTimes => $"{e.Start:HH\\:mm} - {e.End:HH\\:mm}",
        AssignmentKind.Free => "frei",
        AssignmentKind.Vacation => "Urlaub",
        AssignmentKind.Sick => "Krank",
        AssignmentKind.School => "Schule",
        AssignmentKind.Seminar => "Seminar",
        _ => "",
    };
}
