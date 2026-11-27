using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.Core.Import;

public class ImportedEmployee
{
    public string Department { get; set; } = "";
    public int Order { get; set; }
    public string Salutation { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public bool IsTrainee { get; set; }
    public string Role { get; set; } = "";
    public string Note { get; set; } = "";
    public ShiftEntry[] Days { get; set; } = Enumerable.Repeat(ShiftEntry.Unplanned, 7).ToArray();
}

public class ImportedPlan
{
    public DateOnly Monday { get; set; }
    public List<ImportedEmployee> Employees { get; } = [];
    public List<string> Warnings { get; } = [];
}

/// <summary>Liest einen Wochenplan im bisherigen Tabellenlayout (OpenDocument-Tabelle .ods).</summary>
public static partial class OdsPlanImporter
{
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    private const int MaxCols = 80, MaxRepeat = 50, MaxContentBytes = 50_000_000;

    private record Cell(string Text, string? Date, string? Time);

    public static ImportedPlan Read(Stream ods)
    {
        using var zip = new ZipArchive(ods, ZipArchiveMode.Read);
        var entry = zip.GetEntry("content.xml") ?? throw new InvalidDataException("Keine gültige ODS-Datei (content.xml fehlt).");
        if (entry.Length > MaxContentBytes) throw new InvalidDataException("Datei ist ungewöhnlich groß.");
        XDocument doc;
        using (var s = entry.Open())
            doc = XDocument.Load(XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }));

        var table = doc.Descendants(Table + "table").FirstOrDefault()
            ?? throw new InvalidDataException("Keine Tabelle gefunden.");
        var rows = ReadRows(table);

        var headerIdx = rows.FindIndex(r => r.Count > 1 && r[0].Text.StartsWith("KW", StringComparison.OrdinalIgnoreCase)
                                            && r.Any(c => c.Text.Equals("Montag", StringComparison.OrdinalIgnoreCase)));
        if (headerIdx < 0) throw new InvalidDataException("Kopfzeile mit „KW“ und „Montag“ nicht gefunden.");

        var header = rows[headerIdx];
        var dayStart = header.FindIndex(c => c.Text.Equals("Montag", StringComparison.OrdinalIgnoreCase));
        var next = header.FindIndex(dayStart + 1, c => c.Text.Equals("Dienstag", StringComparison.OrdinalIgnoreCase));
        var width = next > dayStart ? next - dayStart : 4;

        var plan = new ImportedPlan { Monday = ReadMonday(rows, headerIdx, dayStart) };

        var department = "Ohne Abteilung";
        var order = 0;
        for (var i = headerIdx + 2; i < rows.Count; i++)
        {
            var row = rows[i];
            var name = row.Count > 0 ? row[0].Text.Trim() : "";
            if (name == "") continue;
            if (name.EndsWith("VK", StringComparison.OrdinalIgnoreCase)) break; // Besetzungszeilen

            if (!row.Skip(1).Any(c => c.Text != ""))
            {
                department = name;
                continue;
            }

            var emp = ParseName(name);
            emp.Department = department;
            emp.Order = ++order;
            for (var d = 0; d < 7; d++)
                emp.Days[d] = ReadDay(row, dayStart + d * width, plan.Warnings, name, d);
            emp.Note = row.Skip(dayStart + 7 * width).Select(c => c.Text.Trim()).FirstOrDefault(t => t != "") ?? "";
            plan.Employees.Add(emp);
        }

        if (plan.Employees.Count == 0) throw new InvalidDataException("Keine Mitarbeiterzeilen gefunden.");
        return plan;
    }

    private static List<List<Cell>> ReadRows(XElement table)
    {
        var rows = new List<List<Cell>>();
        foreach (var row in table.Elements(Table + "table-row"))
        {
            var cells = new List<Cell>();
            foreach (var c in row.Elements().Where(e => e.Name == Table + "table-cell" || e.Name == Table + "covered-table-cell"))
            {
                var text = string.Concat(c.Elements(Text + "p").Select(p => p.Value)).Trim();
                var cell = new Cell(text,
                    (string?)c.Attribute(Office + "date-value"),
                    (string?)c.Attribute(Office + "time-value"));
                var rep = Math.Min((int?)c.Attribute(Table + "number-columns-repeated") ?? 1, MaxCols);
                for (var k = 0; k < rep && cells.Count < MaxCols; k++) cells.Add(cell);
            }

            var rowRep = Math.Min((int?)row.Attribute(Table + "number-rows-repeated") ?? 1, MaxRepeat);
            var empty = cells.All(c => c.Text == "");
            if (empty && rowRep > 1) { rows.Add([]); continue; } // lange leere Blöcke nicht aufblähen
            for (var k = 0; k < rowRep; k++) rows.Add(cells);
        }
        return rows;
    }

    private static DateOnly ReadMonday(List<List<Cell>> rows, int headerIdx, int dayStart)
    {
        var cell = rows[headerIdx + 1].ElementAtOrDefault(dayStart);
        if (cell?.Date is { Length: >= 10 } iso && DateOnly.TryParse(iso[..10], out var d)) return WeekMath.MondayOf(d);
        if (cell is not null && DateOnly.TryParse(cell.Text, new System.Globalization.CultureInfo("de-DE"), out d)) return WeekMath.MondayOf(d);
        throw new InvalidDataException("Datum unter „Montag“ nicht lesbar.");
    }

    private static ShiftEntry ReadDay(List<Cell> row, int col, List<string> warnings, string who, int day)
    {
        var c = row.ElementAtOrDefault(col);
        if (c is null) return ShiftEntry.Unplanned;

        if (c.Time is not null)
        {
            var end = row.ElementAtOrDefault(col + 1);
            if (end?.Time is null) { warnings.Add($"{who}: Tag {day + 1} hat Beginn ohne Ende."); return ShiftEntry.Unplanned; }
            var pause = row.ElementAtOrDefault(col + 2)?.Text ?? "";
            var digits = Digits().Match(pause);
            return new ShiftEntry(AssignmentKind.Work,
                TimeOnly.FromTimeSpan(XmlConvert.ToTimeSpan(c.Time)),
                TimeOnly.FromTimeSpan(XmlConvert.ToTimeSpan(end.Time)),
                digits.Success ? int.Parse(digits.Value) : 0);
        }

        var entry = ShiftParser.Parse(c.Text, []);
        if (entry is null) warnings.Add($"{who}: Tag {day + 1}: „{c.Text}“ nicht erkannt.");
        return entry ?? ShiftEntry.Unplanned;
    }

    /// <summary>"Herr XXXX (Azubi)", "Frau XXXXX", "XXXXX (WS)".</summary>
    public static ImportedEmployee ParseName(string raw)
    {
        var e = new ImportedEmployee();
        var s = raw.Trim();
        var m = Suffix().Match(s);
        if (m.Success)
        {
            var suffix = m.Groups[1].Value.Trim();
            if (suffix.Equals("Azubi", StringComparison.OrdinalIgnoreCase)) e.IsTrainee = true; else e.Role = suffix;
            s = s[..m.Index].Trim();
        }

        var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count > 1 && parts[0] is "Frau" or "Herr") { e.Salutation = parts[0]; parts.RemoveAt(0); }
        if (parts.Count > 1 && parts[0].EndsWith('.')) { e.FirstName = parts[0]; parts.RemoveAt(0); }
        e.LastName = string.Join(' ', parts);
        return e;
    }

    [GeneratedRegex(@"\(([^)]*)\)\s*$")] private static partial Regex Suffix();
    [GeneratedRegex(@"\d+")] private static partial Regex Digits();
}
