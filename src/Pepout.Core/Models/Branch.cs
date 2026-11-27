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

    /// <summary>Mindestbesetzung (Verkauf) je Halbstunde, Montag bis Sonntag. 0 = Ruhetag.</summary>
    public int[] MinStaff { get; set; } = [4, 4, 4, 4, 4, 4, 0];

    /// <summary>Wochenabweichung vom Soll (Std), ab der gewarnt wird.</summary>
    public double WeekDiffWarn { get; set; } = 2;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static BranchConfig FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new BranchConfig();
        try
        {
            var c = JsonSerializer.Deserialize<BranchConfig>(json, Options) ?? new BranchConfig();
            if (c.MinStaff.Length != 7) c.MinStaff = [.. c.MinStaff.Concat(Enumerable.Repeat(0, 7)).Take(7)];
            return c;
        }
        catch (JsonException) { return new BranchConfig(); }
    }
}
