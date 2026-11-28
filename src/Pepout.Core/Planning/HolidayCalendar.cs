namespace Pepout.Core.Planning;

/// <summary>Gesetzliche Feiertage in Deutschland je Bundesland (Kürzel: BW BY BE BB HB HH HE MV NI NW RP SL SN ST SH TH).</summary>
public static class HolidayCalendar
{
    public static readonly IReadOnlyDictionary<string, string> States = new Dictionary<string, string>
    {
        ["BW"] = "Baden-Württemberg", ["BY"] = "Bayern", ["BE"] = "Berlin", ["BB"] = "Brandenburg",
        ["HB"] = "Bremen", ["HH"] = "Hamburg", ["HE"] = "Hessen", ["MV"] = "Mecklenburg-Vorpommern",
        ["NI"] = "Niedersachsen", ["NW"] = "Nordrhein-Westfalen", ["RP"] = "Rheinland-Pfalz", ["SL"] = "Saarland",
        ["SN"] = "Sachsen", ["ST"] = "Sachsen-Anhalt", ["SH"] = "Schleswig-Holstein", ["TH"] = "Thüringen",
    };

    /// <summary>Ostersonntag nach der Gaußschen Osterformel.</summary>
    public static DateOnly Easter(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = (19 * a + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + 2 * e + 2 * i - h - k) % 7;
        var m = (a + 11 * h + 22 * l) / 451;
        var month = (h + l - 7 * m + 114) / 31;
        var day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, day);
    }

    /// <summary>Buß- und Bettag: Mittwoch vor dem 23. November.</summary>
    private static DateOnly RepentanceDay(int year)
    {
        var d = new DateOnly(year, 11, 22);
        while (d.DayOfWeek != DayOfWeek.Wednesday) d = d.AddDays(-1);
        return d;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string), IReadOnlyDictionary<DateOnly, string>> Cache = new();

    public static IReadOnlyDictionary<DateOnly, string> For(int year, string state) =>
        Cache.GetOrAdd((year, (state ?? "").ToUpperInvariant()), key => Compute(key.Item1, key.Item2));

    private static IReadOnlyDictionary<DateOnly, string> Compute(int year, string state)
    {
        var s = (state ?? "").ToUpperInvariant();
        var easter = Easter(year);
        var h = new Dictionary<DateOnly, string>
        {
            [new(year, 1, 1)] = "Neujahr",
            [easter.AddDays(-2)] = "Karfreitag",
            [easter.AddDays(1)] = "Ostermontag",
            [new(year, 5, 1)] = "Tag der Arbeit",
            [easter.AddDays(39)] = "Christi Himmelfahrt",
            [easter.AddDays(50)] = "Pfingstmontag",
            [new(year, 10, 3)] = "Tag der Deutschen Einheit",
            [new(year, 12, 25)] = "1. Weihnachtstag",
            [new(year, 12, 26)] = "2. Weihnachtstag",
        };

        if (s is "BW" or "BY" or "ST") h[new(year, 1, 6)] = "Heilige Drei Könige";
        if (s is "BE" or "MV") h[new(year, 3, 8)] = "Internationaler Frauentag";
        if (s == "BB") { h[easter] = "Ostersonntag"; h[easter.AddDays(49)] = "Pfingstsonntag"; }
        if (s is "BW" or "BY" or "HE" or "NW" or "RP" or "SL") h[easter.AddDays(60)] = "Fronleichnam";
        if (s == "SL") h[new(year, 8, 15)] = "Mariä Himmelfahrt";
        if (s == "TH") h[new(year, 9, 20)] = "Weltkindertag";
        if (s is "BB" or "HB" or "HH" or "MV" or "NI" or "SN" or "ST" or "SH" or "TH") h[new(year, 10, 31)] = "Reformationstag";
        if (s is "BW" or "BY" or "NW" or "RP" or "SL") h[new(year, 11, 1)] = "Allerheiligen";
        if (s == "SN") h[RepentanceDay(year)] = "Buß- und Bettag";
        return h;
    }

    public static bool IsHoliday(DateOnly date, string state) => For(date.Year, state).ContainsKey(date);
}
