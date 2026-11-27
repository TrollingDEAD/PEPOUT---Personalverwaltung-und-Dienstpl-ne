using System.Globalization;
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
    /// <summary>Soll-Stunden pro Woche, falls in der Tabelle vorhanden (leer = 0, z. B. Aushilfen).</summary>
    public double? WeeklyHours { get; set; }
    public ShiftEntry[] Days { get; set; } = Enumerable.Repeat(ShiftEntry.Unplanned, 7).ToArray();
}

public class ImportedPlan
{
    public string Sheet { get; set; } = "";
    public DateOnly Monday { get; set; }
    public List<ImportedEmployee> Employees { get; } = [];
    public List<string> Warnings { get; } = [];
}

/// <summary>
/// Liest Wochenpläne im bisherigen Tabellenlayout (OpenDocument .ods). Die Datei wird gestreamt,
/// damit auch sehr große Arbeitsmappen (viele Blätter) gelesen werden können.
/// </summary>
public static partial class OdsPlanImporter
{
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    private const int MaxCols = 100, MaxRepeat = 50, MaxRows = 400;
    private const long MaxContentBytes = 2_000_000_000;

    private record Cell(string Text, string? Date, string? Time);

    /// <summary>Namen aller Tabellenblätter.</summary>
    public static IReadOnlyList<string> ListSheets(Stream ods)
    {
        using var zip = new ZipArchive(ods, ZipArchiveMode.Read, leaveOpen: true);
        using var reader = OpenContent(zip);
        var names = new List<string>();
        reader.MoveToContent();
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "table" && reader.NamespaceURI == Table.NamespaceName)
            {
                names.Add(reader.GetAttribute("name", Table.NamespaceName) ?? "");
                reader.Skip();
            }
            else reader.Read();
        }
        return names;
    }

    /// <summary>Rohtexte eines Blatts (Zeilen × Zellen) für die Stammdaten-Importe.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> ReadTable(Stream ods, string sheet)
    {
        using var zip = new ZipArchive(ods, ZipArchiveMode.Read, leaveOpen: true);
        using var reader = OpenContent(zip);
        return ReadSheetRows(reader, sheet).Select(r => (IReadOnlyList<string>)r.Select(c => c.Text).ToList()).ToList();
    }

    /// <param name="sheet">Blattname; null = erstes Blatt.</param>
    public static ImportedPlan Read(Stream ods, string? sheet = null)
    {
        using var zip = new ZipArchive(ods, ZipArchiveMode.Read, leaveOpen: true);
        using var reader = OpenContent(zip);
        var rows = ReadSheetRows(reader, sheet);
        return Parse(rows, sheet ?? "");
    }

    private static XmlReader OpenContent(ZipArchive zip)
    {
        var entry = zip.GetEntry("content.xml") ?? throw new InvalidDataException("Keine gültige ODS-Datei (content.xml fehlt).");
        if (entry.Length > MaxContentBytes) throw new InvalidDataException("Datei ist ungewöhnlich groß.");
        return XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CloseInput = true });
    }

    private static List<List<Cell>> ReadSheetRows(XmlReader reader, string? sheet)
    {
        var rows = new List<List<Cell>>();
        var inSheet = false;
        reader.MoveToContent();
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "table" && reader.NamespaceURI == Table.NamespaceName)
            {
                var name = reader.GetAttribute("name", Table.NamespaceName);
                if (sheet is null || string.Equals(name, sheet, StringComparison.Ordinal)) { inSheet = true; reader.Read(); continue; }
                reader.Skip();
                continue;
            }

            if (inSheet)
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "table-row" && reader.NamespaceURI == Table.NamespaceName)
                {
                    AddRow(rows, (XElement)XNode.ReadFrom(reader));
                    if (rows.Count >= MaxRows) break;
                    continue;
                }
                if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "table") break;
            }
            reader.Read();
        }
        if (!inSheet) throw new InvalidDataException($"Blatt „{sheet}“ nicht gefunden.");
        return rows;
    }

    private static void AddRow(List<List<Cell>> rows, XElement row)
    {
        var cells = new List<Cell>();
        foreach (var c in row.Elements().Where(e => e.Name == Table + "table-cell" || e.Name == Table + "covered-table-cell"))
        {
            var text = string.Concat(c.Elements(Text + "p").Select(p => p.Value)).Trim();
            var cell = new Cell(text, (string?)c.Attribute(Office + "date-value"), (string?)c.Attribute(Office + "time-value"));
            var rep = Math.Min((int?)c.Attribute(Table + "number-columns-repeated") ?? 1, MaxCols);
            for (var k = 0; k < rep && cells.Count < MaxCols; k++) cells.Add(cell);
        }

        var rowRep = Math.Min((int?)row.Attribute(Table + "number-rows-repeated") ?? 1, MaxRepeat);
        if (cells.All(c => c.Text == "") && rowRep > 1) { rows.Add([]); return; } // lange leere Blöcke nicht aufblähen
        for (var k = 0; k < rowRep; k++) rows.Add(cells);
    }

    private static ImportedPlan Parse(List<List<Cell>> rows, string sheet)
    {
        var headerIdx = rows.FindIndex(r => r.Count > 1 && r[0].Text.StartsWith("KW", StringComparison.OrdinalIgnoreCase)
                                            && r.Any(c => c.Text.Equals("Montag", StringComparison.OrdinalIgnoreCase)));
        if (headerIdx < 0) throw new InvalidDataException("Kopfzeile mit „KW“ und „Montag“ nicht gefunden.");

        var header = rows[headerIdx];
        var dayStart = header.FindIndex(c => c.Text.Equals("Montag", StringComparison.OrdinalIgnoreCase));
        var next = header.FindIndex(dayStart + 1, c => c.Text.Equals("Dienstag", StringComparison.OrdinalIgnoreCase));
        var width = next > dayStart ? next - dayStart : 4;
        var noteCol = header.FindIndex(c => c.Text.Equals("Hinweise", StringComparison.OrdinalIgnoreCase));
        if (noteCol < 0) noteCol = dayStart + 7 * width;
        var labels = headerIdx + 2 < rows.Count ? rows[headerIdx + 2] : [];
        var sollCol = labels.FindIndex(c => c.Text.Equals("Soll", StringComparison.OrdinalIgnoreCase));

        var plan = new ImportedPlan { Sheet = sheet, Monday = ReadMonday(rows, headerIdx, dayStart) };

        string? department = null;
        var order = 0;
        for (var i = headerIdx + 2; i < rows.Count; i++)
        {
            var row = rows[i];
            var name = row.Count > 0 ? row[0].Text.Trim() : "";
            if (name == "") continue;
            if (name.EndsWith("VK", StringComparison.OrdinalIgnoreCase)) break; // Besetzungszeilen

            var isSection = !row.Skip(1).Any(c => c.Text != "");
            if (isSection) { department = name; continue; }
            if (department is null) continue; // Kopf-/Prüfzeilen vor dem ersten Abschnitt

            var emp = ParseName(name);
            emp.Department = department;
            emp.Order = ++order;
            for (var d = 0; d < 7; d++)
                emp.Days[d] = ReadDay(row, dayStart + d * width, plan.Warnings, name, d);
            emp.Note = row.ElementAtOrDefault(noteCol)?.Text.Trim() ?? "";
            if (sollCol >= 0)
            {
                var s = row.ElementAtOrDefault(sollCol)?.Text ?? "";
                emp.WeeklyHours = double.TryParse(s, NumberStyles.Float, new CultureInfo("de-DE"), out var h) ? h : 0;
            }
            plan.Employees.Add(emp);
        }

        if (plan.Employees.Count == 0) throw new InvalidDataException("Keine Mitarbeiterzeilen gefunden.");
        return plan;
    }

    private static DateOnly ReadMonday(List<List<Cell>> rows, int headerIdx, int dayStart)
    {
        var cell = rows[headerIdx + 1].ElementAtOrDefault(dayStart);
        if (cell?.Date is { Length: >= 10 } iso && DateOnly.TryParse(iso[..10], CultureInfo.InvariantCulture, out var d)) return WeekMath.MondayOf(d);
        if (cell is not null && DateOnly.TryParse(cell.Text, new CultureInfo("de-DE"), out d)) return WeekMath.MondayOf(d);
        throw new InvalidDataException("Datum unter „Montag“ nicht lesbar.");
    }

    private static bool TryTime(Cell? c, out TimeOnly time)
    {
        time = default;
        if (c is null) return false;
        if (c.Time is not null) { time = TimeOnly.FromTimeSpan(XmlConvert.ToTimeSpan(c.Time)); return true; }
        return ShiftParser.TryParseClock(c.Text, out time);
    }

    private static ShiftEntry ReadDay(List<Cell> row, int col, List<string> warnings, string who, int day)
    {
        var c = row.ElementAtOrDefault(col);
        if (c is null) return ShiftEntry.Unplanned;

        if (TryTime(c, out var start))
        {
            if (!TryTime(row.ElementAtOrDefault(col + 1), out var end))
            {
                warnings.Add($"{who}: Tag {day + 1} hat Beginn ohne Ende.");
                return ShiftEntry.Unplanned;
            }
            var span = end > start ? end - start : TimeSpan.FromHours(24) - (start - end);
            var digits = Digits().Match(row.ElementAtOrDefault(col + 2)?.Text ?? "");
            return new ShiftEntry(AssignmentKind.Work, start, end, digits.Success ? int.Parse(digits.Value) : BreakRules.Default(span));
        }

        var entry = ShiftParser.Parse(c.Text, []);
        if (entry is null) warnings.Add($"{who}: Tag {day + 1}: „{c.Text}“ nicht erkannt.");
        return entry ?? ShiftEntry.Unplanned;
    }

    /// <summary>Formate wie "Herr Beispiel (Azubi)", "Frau N. Muster", "Herr Probe (WS)".</summary>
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
