using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Pepout.Core.Import;

/// <summary>Excel-Dateien (.xlsx) einlesen: dieselben Blätter und Pläne wie bei .ods, ohne Excel oder Fremdbibliotheken.</summary>
public static partial class OdsPlanImporter
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    /// <summary>true bei Excel-Dateien (.xlsx, .xlsm), sonst wird OpenDocument erwartet.</summary>
    public static bool IsExcel(string path) => Path.GetExtension(path).ToLowerInvariant() is ".xlsx" or ".xlsm";

    public static IReadOnlyList<string> ListSheetsXlsx(Stream xlsx)
    {
        using var zip = new ZipArchive(xlsx, ZipArchiveMode.Read, leaveOpen: true);
        return Sheets(zip).Select(s => s.Name).ToList();
    }

    public static IReadOnlyList<IReadOnlyList<string>> ReadTableXlsx(Stream xlsx, string sheet)
    {
        using var zip = new ZipArchive(xlsx, ZipArchiveMode.Read, leaveOpen: true);
        return ReadXlsxRows(zip, sheet).Select(r => (IReadOnlyList<string>)r.Select(c => c.Text).ToList()).ToList();
    }

    public static ImportedPlan ReadXlsx(Stream xlsx, string? sheet = null)
    {
        using var zip = new ZipArchive(xlsx, ZipArchiveMode.Read, leaveOpen: true);
        var name = sheet ?? Sheets(zip).FirstOrDefault().Name ?? throw new InvalidDataException("Die Datei enthält kein Tabellenblatt.");
        return Parse(ReadXlsxRows(zip, name), name);
    }

    private static XDocument Load(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path.TrimStart('/')) ?? throw new InvalidDataException($"Keine gültige Excel-Datei ({path} fehlt).");
        if (entry.Length > MaxContentBytes) throw new InvalidDataException("Datei ist ungewöhnlich groß.");
        using var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        return XDocument.Load(reader);
    }

    private static List<(string Name, string Path)> Sheets(ZipArchive zip)
    {
        var workbook = Load(zip, "xl/workbook.xml");
        var rels = Load(zip, "xl/_rels/workbook.xml.rels").Descendants(PkgRel + "Relationship").ToDictionary(r => (string)r.Attribute("Id")!, r => (string)r.Attribute("Target")!);
        var list = new List<(string, string)>();
        foreach (var s in workbook.Descendants(Main + "sheet"))
        {
            var id = (string?)s.Attribute(Rel + "id");
            if (id is null || !rels.TryGetValue(id, out var target)) continue;
            list.Add(((string)s.Attribute("name")!, target.StartsWith('/') ? target[1..] : "xl/" + target));
        }
        return list;
    }

    private static List<string> SharedStrings(ZipArchive zip)
    {
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry is null) return [];
        using var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        return XDocument.Load(reader).Descendants(Main + "si").Select(si => string.Concat(si.Descendants(Main + "t").Select(t => t.Value))).ToList();
    }

    private enum Fmt { General, Date, Time, DateTime }

    /// <summary>Zahlenformat jedes Zellstils: Datum, Uhrzeit oder gewöhnlich.</summary>
    private static List<Fmt> Styles(ZipArchive zip)
    {
        var entry = zip.GetEntry("xl/styles.xml");
        if (entry is null) return [];
        using var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var doc = XDocument.Load(reader);
        var custom = doc.Descendants(Main + "numFmt").ToDictionary(n => (int)n.Attribute("numFmtId")!, n => (string)n.Attribute("formatCode")!);
        var result = new List<Fmt>();
        foreach (var xf in doc.Descendants(Main + "cellXfs").Elements(Main + "xf"))
            result.Add(Classify((int?)xf.Attribute("numFmtId") ?? 0, custom));
        return result;
    }

    private static Fmt Classify(int id, Dictionary<int, string> custom)
    {
        if (id is 14 or (>= 15 and <= 17) or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 34 or 35 or 36 or (>= 50 and <= 58)) return Fmt.Date;
        if (id is >= 18 and <= 21 or 45 or 46 or 47) return Fmt.Time;
        if (id == 22) return Fmt.DateTime;
        if (!custom.TryGetValue(id, out var code)) return Fmt.General;

        // Anführungszeichen und eckige Klammern (Farben, Bedingungen) herausnehmen, dann nach Zeichen suchen
        var stripped = System.Text.RegularExpressions.Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.", "");
        var hasDate = stripped.IndexOfAny(['d', 'D', 'y', 'Y']) >= 0;
        var hasTime = stripped.IndexOfAny(['h', 'H', 's', 'S']) >= 0;
        return hasDate && hasTime ? Fmt.DateTime : hasDate ? Fmt.Date : hasTime ? Fmt.Time : Fmt.General;
    }

    private static int ColumnIndex(string reference)
    {
        var n = 0;
        foreach (var ch in reference)
        {
            if (!char.IsLetter(ch)) break;
            n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return n - 1;
    }

    private static List<List<Cell>> ReadXlsxRows(ZipArchive zip, string sheet)
    {
        var sheets = Sheets(zip);
        var match = sheets.FirstOrDefault(s => string.Equals(s.Name, sheet, StringComparison.Ordinal));
        if (match.Name is null) throw new InvalidDataException($"Blatt „{sheet}“ nicht gefunden.");

        var strings = SharedStrings(zip);
        var styles = Styles(zip);
        var entry = zip.GetEntry(match.Path) ?? throw new InvalidDataException("Blattdaten fehlen.");
        var rows = new List<List<Cell>>();
        using var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        reader.MoveToContent();
        var lastRow = 0;

        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "row" && reader.NamespaceURI == Main.NamespaceName)
            {
                var row = (XElement)XNode.ReadFrom(reader);
                var number = (int?)row.Attribute("r") ?? lastRow + 1;
                while (lastRow + 1 < number && rows.Count < MaxRows) { rows.Add([]); lastRow++; }   // leere Zeilen dazwischen erhalten
                var cells = new List<Cell>();
                foreach (var c in row.Elements(Main + "c"))
                {
                    var col = c.Attribute("r") is { } r ? ColumnIndex((string)r) : cells.Count;
                    if (col >= MaxCols) continue;
                    while (cells.Count < col) cells.Add(new Cell("", null, null));
                    cells.Add(ToCell(c, strings, styles));
                }
                rows.Add(cells);
                lastRow = number;
                if (rows.Count >= MaxRows) break;
                continue;
            }
            reader.Read();
        }
        return rows;
    }

    private static Cell ToCell(XElement c, List<string> strings, List<Fmt> styles)
    {
        var type = (string?)c.Attribute("t");
        var raw = (string?)c.Element(Main + "v") ?? "";
        switch (type)
        {
            case "s":
                return new Cell(int.TryParse(raw, out var i) && i >= 0 && i < strings.Count ? strings[i].Trim() : "", null, null);
            case "inlineStr":
                return new Cell(string.Concat(c.Descendants(Main + "t").Select(t => t.Value)).Trim(), null, null);
            case "str" or "e":
                return new Cell(raw.Trim(), null, null);
            case "b":
                return new Cell(raw == "1" ? "WAHR" : "FALSCH", null, null);
        }

        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return new Cell(raw.Trim(), null, null);
        var style = (int?)c.Attribute("s") ?? 0;
        var fmt = style >= 0 && style < styles.Count ? styles[style] : Fmt.General;
        switch (fmt)
        {
            case Fmt.Date or Fmt.DateTime:
            {
                var date = DateTime.FromOADate(number);
                var iso = date.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
                return new Cell(fmt == Fmt.Date ? date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : date.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture), iso, null);
            }
            case Fmt.Time:
            {
                var span = TimeSpan.FromDays(number - Math.Floor(number));
                span = TimeSpan.FromSeconds(Math.Round(span.TotalSeconds / 60) * 60);   // auf Minuten runden (Excel speichert Brüche)
                return new Cell(span.ToString(@"hh\:mm", CultureInfo.InvariantCulture), null, XmlConvert.ToString(span));
            }
            default:
                return new Cell(number.ToString("0.##########", CultureInfo.InvariantCulture), null, null);
        }
    }
}
