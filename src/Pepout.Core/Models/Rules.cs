namespace Pepout.Core.Models;

public enum CustomRuleType
{
    /// <summary>In diesem Zeitfenster müssen mindestens N Personen mit einer Fähigkeit anwesend sein.</summary>
    MinSkill,
    /// <summary>In diesem Zeitfenster müssen mindestens N Verkaufskräfte anwesend sein.</summary>
    MinStaff,
    /// <summary>Höchstens N Personen (einer Abteilung oder alle) dürfen gleichzeitig abwesend sein (Urlaub, Krank, Frei, Schule, Seminar).</summary>
    MaxAbsent,
}

/// <summary>Eine selbst definierte Regel der Filiale, z. B. "Samstag 10–18 Uhr mindestens 1 Person mit Kasse".</summary>
public class CustomRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public CustomRuleType Type { get; set; } = CustomRuleType.MinSkill;
    public bool Enabled { get; set; } = true;
    /// <summary>True = Fehler, false = Warnung.</summary>
    public bool Strict { get; set; }
    /// <summary>Gilt an diesen Wochentagen (Montag bis Sonntag).</summary>
    public bool[] Days { get; set; } = [true, true, true, true, true, true, false];
    public TimeOnly From { get; set; } = new(9, 30);
    public TimeOnly To { get; set; } = new(20, 0);
    public string Skill { get; set; } = "";
    /// <summary>Nur für MaxAbsent: Abteilung, leer = alle.</summary>
    public string Department { get; set; } = "";
    public int Count { get; set; } = 1;
}

public enum SurchargeKind { Sunday, Holiday, TimeWindow }

/// <summary>Zuschlagsregel für die Abrechnung, z. B. Sonntag 50 %, Feiertag 100 %, Spätdienst 20–24 Uhr 25 %. Die Werte richten sich nach Tarif- oder Arbeitsvertrag.</summary>
public class SurchargeRule
{
    public string Name { get; set; } = "";
    public SurchargeKind Kind { get; set; }
    public TimeOnly From { get; set; } = new(20, 0);
    public TimeOnly To { get; set; } = new(23, 59);
    public double Percent { get; set; }
}

/// <summary>Ein Tag mit abweichender Öffnung: geschlossen, andere Zeiten oder andere Mindestbesetzung (z. B. verkaufsoffener Sonntag, Heiligabend).</summary>
public class DayOverride
{
    public DateOnly Date { get; set; }
    public bool Closed { get; set; }
    public TimeOnly? From { get; set; }
    public TimeOnly? To { get; set; }
    /// <summary>null = Mindestbesetzung des Wochentags.</summary>
    public int? MinStaff { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>So ist ein Tag tatsächlich geöffnet: berücksichtigt Ruhetage, Feiertage und abweichende Tage.</summary>
public record DayProfile(bool Closed, TimeOnly From, TimeOnly To, int MinStaff, string? Label)
{
    public bool Contains(TimeOnly slot) => slot >= From && slot < To;
}

/// <summary>Einstellung einer eingebauten Prüfung: ausschalten oder die Schwere ändern.</summary>
public class CheckSetting
{
    public bool Enabled { get; set; } = true;
    /// <summary>null = Standardschwere der Prüfung, true = Fehler, false = Warnung.</summary>
    public bool? Strict { get; set; }
}

/// <summary>Verbindliche Regeln einer Person (Vertrag, Gesundheit, Jugendschutz). Anders als Wünsche sind sie nicht verhandelbar.</summary>
public class PersonRule
{
    public int EmployeeId { get; set; }
    /// <summary>Feste freie Wochentage (Montag bis Sonntag).</summary>
    public bool[] FreeDays { get; set; } = new bool[7];
    public bool NoEarly { get; set; }
    public bool NoLate { get; set; }
    /// <summary>0 = Filial-Standard.</summary>
    public int MaxConsecutiveDays { get; set; }
    /// <summary>0 = keine Grenze.</summary>
    public int MaxDaysPerWeek { get; set; }
    public double MaxHoursPerDay { get; set; }
    public double MinWeekHours { get; set; }
    public double MaxWeekHours { get; set; }
    public string Note { get; set; } = "";

    public bool IsEmpty =>
        !FreeDays.Any(d => d) && !NoEarly && !NoLate && MaxConsecutiveDays <= 0 && MaxDaysPerWeek <= 0
        && MaxHoursPerDay <= 0 && MinWeekHours <= 0 && MaxWeekHours <= 0;

    /// <summary>Kurzfassung für Listen.</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            var names = new[] { "Mo", "Di", "Mi", "Do", "Fr", "Sa", "So" };
            var free = names.Where((_, i) => i < FreeDays.Length && FreeDays[i]).ToList();
            if (free.Count > 0) parts.Add("frei: " + string.Join(", ", free));
            if (NoEarly) parts.Add("kein Früh");
            if (NoLate) parts.Add("kein Spät");
            if (MaxConsecutiveDays > 0) parts.Add($"max. {MaxConsecutiveDays} Tage am Stück");
            if (MaxDaysPerWeek > 0) parts.Add($"max. {MaxDaysPerWeek} Tage/Woche");
            if (MaxHoursPerDay > 0) parts.Add($"max. {MaxHoursPerDay:0.#} Std/Tag");
            if (MinWeekHours > 0 || MaxWeekHours > 0)
                parts.Add($"Woche {(MinWeekHours > 0 ? MinWeekHours.ToString("0.#") : "–")}–{(MaxWeekHours > 0 ? MaxWeekHours.ToString("0.#") : "–")} Std");
            return string.Join(" · ", parts);
        }
    }
}
