using System.Globalization;

namespace Pepout.Core.Import;

public record SkillColumn(string Name, int MinPresent);

/// <param name="Marks">Je Mitarbeiter (Name wie im Plan) die Namen der Fähigkeiten, die mit "x" markiert sind.</param>
public record SkillImport(IReadOnlyList<SkillColumn> Skills, IReadOnlyDictionary<string, IReadOnlyList<string>> Marks);

public record StaffMasterRow(string Name, double? WeeklyHours, double Carry, int? VacationDays);

public record StaffMasterImport(IReadOnlyList<StaffMasterRow> Rows);

/// <summary>Liest die Stammdaten-Blätter "Fähigkeiten" und "Mitarbeiter" aus der bisherigen Mappe.</summary>
public static class MasterImport
{
    private static readonly CultureInfo De = new("de-DE");

    private static string At(IReadOnlyList<string> row, int i) => i < row.Count ? row[i].Trim() : "";

    private static bool IsLone(IReadOnlyList<string> row) => At(row, 0) != "" && row.Skip(1).All(c => c.Trim() == "");

    public static SkillImport ParseSkills(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var header = rows.ToList().FindIndex(r => At(r, 0).Equals("Mitarbeiter", StringComparison.OrdinalIgnoreCase));
        if (header < 0) throw new InvalidDataException("Kopfzeile „Mitarbeiter“ nicht gefunden.");

        var columns = new List<(int Col, string Name)>();
        for (var c = 1; c < rows[header].Count; c++)
        {
            var name = At(rows[header], c);
            if (name.Equals("Anzahl", StringComparison.OrdinalIgnoreCase)) break;
            if (name != "") columns.Add((c, name));
        }

        var minRow = header + 1 < rows.Count && At(rows[header + 1], 0).StartsWith("Mind", StringComparison.OrdinalIgnoreCase) ? rows[header + 1] : null;
        var skills = columns.Select(c => new SkillColumn(c.Name,
            minRow is not null && int.TryParse(At(minRow, c.Col), out var m) ? m : 0)).ToList();

        var marks = new Dictionary<string, IReadOnlyList<string>>();
        for (var i = header + (minRow is null ? 1 : 2); i < rows.Count; i++)
        {
            var r = rows[i];
            var name = At(r, 0);
            if (name == "" || IsLone(r)) continue;
            marks[name] = columns.Where(c => At(r, c.Col).Equals("x", StringComparison.OrdinalIgnoreCase)).Select(c => c.Name).ToList();
        }
        return new SkillImport(skills, marks);
    }

    public static StaffMasterImport ParseStaff(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var header = rows.ToList().FindIndex(r => At(r, 0).Equals("Name", StringComparison.OrdinalIgnoreCase) && At(r, 1).StartsWith("Soll", StringComparison.OrdinalIgnoreCase));
        if (header < 0) throw new InvalidDataException("Kopfzeile „Name / Soll“ nicht gefunden.");

        var list = new List<StaffMasterRow>();
        for (var i = header + 1; i < rows.Count; i++)
        {
            var r = rows[i];
            var name = At(r, 0);
            if (name == "" || IsLone(r)) continue;
            double? soll = double.TryParse(At(r, 1), NumberStyles.Float, De, out var s) ? s : null;
            var carry = double.TryParse(At(r, 3), NumberStyles.Float, De, out var c) ? c : 0;
            int? vac = int.TryParse(At(r, 9), out var v) ? v : null;
            list.Add(new StaffMasterRow(name, soll, carry, vac));
        }
        return new StaffMasterImport(list);
    }
}
