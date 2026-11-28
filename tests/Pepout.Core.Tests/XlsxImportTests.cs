using System.IO.Compression;
using System.Text;
using Pepout.Core.Import;
using Xunit;

namespace Pepout.Core.Tests;

public class XlsxImportTests
{
    /// <summary>Baut eine kleine Excel-Arbeitsmappe im Speicher: Kopfzeile mit KW und Wochentagen, ein Datum, zwei Personen.</summary>
    private static MemoryStream Workbook()
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string xml)
            {
                var e = zip.CreateEntry(path);
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            Add("xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"KW 10\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"Liste\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>");
            Add("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Target=\"worksheets/sheet2.xml\"/></Relationships>");
            Add("xl/sharedStrings.xml", "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>KW 10</t></si><si><t>Montag</t></si><si><t>Dienstag</t></si><si><t>Hinweise</t></si><si><t>Frau Muster</t></si><si><t>1</t></si><si><t>Name</t></si><si><t>Kasse</t></si></sst>");
            // Stil 0 = Standard, 1 = Datum (14), 2 = Uhrzeit (20), 3 = eigenes Format "dd.mm.yyyy"
            Add("xl/styles.xml", "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"dd\\.mm\\.yyyy\"/></numFmts><cellXfs count=\"4\"><xf numFmtId=\"0\"/><xf numFmtId=\"14\"/><xf numFmtId=\"20\"/><xf numFmtId=\"164\"/></cellXfs></styleSheet>");
            // 2026-03-02 = Seriennummer 46083
            Add("xl/worksheets/sheet1.xml", "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"C1\" t=\"s\"><v>1</v></c><c r=\"D1\" t=\"s\"><v>2</v></c><c r=\"E1\" t=\"s\"><v>3</v></c></row>" +
                "<row r=\"2\"><c r=\"C2\" s=\"1\"><v>46083</v></c></row>" +
                "<row r=\"4\"><c r=\"A4\" t=\"s\"><v>7</v></c></row>" +
                "<row r=\"5\"><c r=\"A5\" t=\"s\"><v>4</v></c><c r=\"C5\" s=\"2\"><v>0.395833333333333</v></c><c r=\"D5\" t=\"s\"><v>5</v></c></row>" +
                "</sheetData></worksheet>");
            Add("xl/worksheets/sheet2.xml", "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData><row r=\"1\"><c r=\"A1\" t=\"s\"><v>6</v></c><c r=\"B1\" s=\"3\"><v>46083</v></c><c r=\"C1\"><v>40.5</v></c></row></sheetData></worksheet>");
        }
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Sheets_are_listed_by_name_and_filename_decides_the_format()
    {
        using var wb = Workbook();

        Assert.Equal(["KW 10", "Liste"], OdsPlanImporter.ListSheetsXlsx(wb));
        Assert.True(OdsPlanImporter.IsExcel("plan.XLSX"));
        Assert.True(OdsPlanImporter.IsExcel(@"C:\x\plan.xlsm"));
        Assert.False(OdsPlanImporter.IsExcel("plan.ods"));
    }

    [Fact]
    public void Cells_keep_strings_dates_times_and_numbers_apart_and_empty_rows_and_columns_in_place()
    {
        using var wb = Workbook();

        var table = OdsPlanImporter.ReadTableXlsx(wb, "KW 10");

        Assert.Equal(5, table.Count);                         // Zeile 3 ist leer und bleibt erhalten
        Assert.Equal("KW 10", table[0][0]);
        Assert.Equal("Montag", table[0][2]);
        Assert.Equal("02.03.2026", table[1][2]);             // Datum als Datum, nicht als Zahl 46083
        Assert.Empty(table[2]);
        Assert.Equal("Frau Muster", table[4][0]);
        Assert.Equal("", table[4][1]);                        // Lücke zwischen A und C bleibt erhalten
        Assert.Equal("09:30", table[4][2]);                   // 0,3958333 = 09:30 Uhr
        Assert.Equal("1", table[4][3]);
    }

    [Fact]
    public void Custom_date_formats_and_plain_numbers_are_recognised()
    {
        using var wb = Workbook();

        var row = OdsPlanImporter.ReadTableXlsx(wb, "Liste")[0];

        Assert.Equal("Name", row[0]);
        Assert.Equal("02.03.2026", row[1]);
        Assert.Equal("40.5", row[2]);
    }

    [Fact]
    public void A_missing_sheet_or_a_broken_file_gives_a_clear_error()
    {
        using var wb = Workbook();
        Assert.Throws<InvalidDataException>(() => OdsPlanImporter.ReadTableXlsx(wb, "gibt es nicht"));

        using var notExcel = new MemoryStream(Encoding.UTF8.GetBytes("kein zip"));
        Assert.ThrowsAny<Exception>(() => OdsPlanImporter.ListSheetsXlsx(notExcel));
    }

    [Fact]
    public void Plan_import_reads_the_week_from_an_excel_sheet_like_from_an_ods_sheet()
    {
        using var wb = Workbook();

        var plan = OdsPlanImporter.ReadXlsx(wb, "KW 10");

        Assert.Equal(new DateOnly(2026, 3, 2), plan.Monday);
        Assert.Contains(plan.Employees, e => e.LastName == "Muster");
    }
}
