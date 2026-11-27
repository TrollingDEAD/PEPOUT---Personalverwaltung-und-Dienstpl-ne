using System.Text.Json;

namespace Pepout.Core.Models;

/// <summary>Eine Filiale. Mitarbeiter, Abteilungen, Schichtvorlagen und Regeln gehören immer zu genau einer Filiale.</summary>
public class Branch
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }

    /// <summary>Regeln und Einstellungen dieser Filiale als JSON (siehe <see cref="BranchConfig"/>).</summary>
    public string ConfigJson { get; set; } = "";

    public BranchConfig Config
    {
        get => BranchConfig.FromJson(ConfigJson);
        set => ConfigJson = value.ToJson();
    }
}

/// <summary>Filialspezifische Regeln. Neue Felder bekommen Standardwerte, alte Daten bleiben lesbar.</summary>
public class BranchConfig
{
    /// <summary>Früh = Beginn vor dieser Uhrzeit.</summary>
    public TimeOnly EarlyBefore { get; set; } = new(10, 30);
    /// <summary>Spät = Ende ab dieser Uhrzeit (sofern nicht Früh).</summary>
    public TimeOnly LateFrom { get; set; } = new(19, 0);
    public TimeOnly OpenFrom { get; set; } = new(9, 30);
    public TimeOnly OpenTo { get; set; } = new(20, 0);

    /// <summary>Wie viele dürfen gleichzeitig im Urlaub sein (Warnung bei mehr).</summary>
    public int MaxVacationParallel { get; set; } = 2;

    /// <summary>Reguläre Verkaufstage Montag bis Sonntag (Urlaubstage zählen nur an Verkaufstagen).</summary>
    public bool[] SalesDays { get; set; } = [true, true, true, true, true, true, false];

    /// <summary>Mindestbesetzung (Verkauf) je Halbstunde, Montag bis Sonntag. 0 = Ruhetag.</summary>
    public int[] MinStaff { get; set; } = [4, 4, 4, 4, 4, 4, 0];

    /// <summary>Wochenabweichung vom Soll (Std), ab der gewarnt wird.</summary>
    public double WeekDiffWarn { get; set; } = 2;

    /// <summary>Bundesland-Kürzel für die Feiertage (z. B. SN, BY, NW).</summary>
    public string State { get; set; } = "SN";

    /// <summary>Name der Fähigkeit, die an der Kasse gebraucht wird (leer = keine Kassenprüfung).</summary>
    public string CashSkill { get; set; } = "Kasse";
    /// <summary>Fähigkeit für den Kassenabschluss bei Ladenschluss (leer = keine Prüfung).</summary>
    public string CloseSkill { get; set; } = "Kassenabschluss";

    /// <summary>Stundenkonto: Warnung und Alarm ab dieser Abweichung (Std).</summary>
    public double AccountWarn { get; set; } = 10;
    public double AccountAlert { get; set; } = 20;

    /// <summary>Mindestens so viele Sonntage im Jahr müssen frei sein (ArbZG §11).</summary>
    public int MinFreeSundays { get; set; } = 15;

    /// <summary>Höchstens so viele Arbeitstage am Stück (0 = nicht prüfen). Personen können eine eigene Grenze haben.</summary>
    public int MaxConsecutiveDays { get; set; } = 6;

    /// <summary>Selbst definierte Regeln dieser Filiale.</summary>
    public List<CustomRule> CustomRules { get; set; } = [];

    /// <summary>Eingebaute Prüfungen ausschalten oder in der Schwere ändern, nach Schlüssel (z. B. "empty", "wishes").</summary>
    public Dictionary<string, CheckSetting> CheckSettings { get; set; } = [];

    /// <summary>Verbindliche Regeln einzelner Personen.</summary>
    public List<PersonRule> PersonRules { get; set; } = [];

    public PersonRule? RuleFor(int employeeId) => PersonRules.FirstOrDefault(r => r.EmployeeId == employeeId);

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static BranchConfig FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new BranchConfig();
        try
        {
            var c = JsonSerializer.Deserialize<BranchConfig>(json, Options) ?? new BranchConfig();
            if (c.MinStaff.Length != 7) c.MinStaff = [.. c.MinStaff.Concat(Enumerable.Repeat(0, 7)).Take(7)];
            if (c.SalesDays.Length != 7) c.SalesDays = [.. c.SalesDays.Concat(Enumerable.Repeat(false, 7)).Take(7)];
            c.CustomRules ??= [];
            c.CheckSettings ??= [];
            c.PersonRules ??= [];
            foreach (var r in c.CustomRules) if (r.Days is not { Length: 7 }) r.Days = [.. (r.Days ?? []).Concat(Enumerable.Repeat(false, 7)).Take(7)];
            foreach (var r in c.PersonRules) if (r.FreeDays is not { Length: 7 }) r.FreeDays = [.. (r.FreeDays ?? []).Concat(Enumerable.Repeat(false, 7)).Take(7)];
            return c;
        }
        catch (JsonException) { return new BranchConfig(); }
    }
}
