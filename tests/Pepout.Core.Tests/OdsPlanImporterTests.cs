using System.IO.Compression;
using System.Text;
using Pepout.Core.Import;
using Pepout.Core.Models;

namespace Pepout.Core.Tests;

/// <summary>Nur erfundene Daten – echte Dienstpläne gehören nie ins Repository.</summary>
public class OdsPlanImporterTests
{
    private static string T(string v) => $"<table:table-cell office:value-type=\"string\"><text:p>{v}</text:p></table:table-cell>";
    private static string Empty => "<table:table-cell/>";
    private static string Time(string iso, string text) =>
        $"<table:table-cell office:value-type=\"time\" office:time-value=\"{iso}\"><text:p>{text}</text:p></table:table-cell>";
    private static string Row(params string[] cells) => "<table:table-row>" + string.Concat(cells) + "</table:table-row>";

    private static Stream BuildOds()
    {
        var days = new[] { "Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag" };
        string DayHeader() => string.Concat(days.Select(d => T(d) + Empty + Empty + Empty));

        var rows = string.Concat(
            Row(T("KW 3"), Empty, DayHeader()),
            Row(Empty, Empty,
                "<table:table-cell office:value-type=\"date\" office:date-value=\"2026-01-12\"><text:p>12.01.26</text:p></table:table-cell>"),
            Row(Empty, Empty, T("Beginn")),
            Row(T("Abteilung A")),
            Row(T("Frau Muster"), Empty,
                Time("PT09H30M00S", "09:30") + Time("PT18H00M00S", "18:00") + T("30 Min") + Empty,   // Mo
                T("URLAUB") + Empty + Empty + Empty,                                                  // Di
                T("-- : --") + Empty + Empty + Empty,                                                 // Mi
                T("FREI / GLEITZEIT") + Empty + Empty + Empty,                                        // Do
                Empty, Empty, Empty, Empty, Empty, Empty, Empty, Empty, Empty, Empty, Empty, Empty,
                T("MO → Test")),
            Row(T("Herr Beispiel (Azubi)"), Empty, T("SCHULE")),
            Row(T("Frau N. Probe (WS)"), Empty, T("KRANK")),
            Row(T("Früh VK"), Empty, T("5")));

        // Zweites Blatt im neueren Layout: kein Spacer, Σ/Soll/±/Hinweise, Prüfzeilen vor dem ersten Abschnitt.
        var rich = string.Concat(
            Row(T("KW 4 · 2026"), string.Concat(days.Select(d => T(d) + Empty + Empty + Empty)), T("Σ"), Empty, Empty, T("Hinweise")),
            Row(Empty,
                "<table:table-cell office:value-type=\"date\" office:date-value=\"2026-01-19\"><text:p>19.01.2026</text:p></table:table-cell>"),
            Row(T("Wochen-Check"), T("Beginn") + Empty + Empty + Empty,
                string.Concat(Enumerable.Repeat(Empty, 24)), T("Σ Std"), T("Soll")),
            Row(T("Wochen-Check Zeile"), T("9 Hinweise")),
            Row(T("Abteilung B")),
            Row(T("Frau Probe"),
                Time("PT09H30M00S", "09:30") + Time("PT20H00M00S", "20:00") + Empty + Empty,   // Mo ohne Pause
                T("DURCH") + Empty + Empty + Empty,                                            // Di
                string.Concat(Enumerable.Repeat(Empty, 20)),
                T("40,00"), T("40"), T("0,00"), T("MI → Hinweis")),
            Row(T("Früh VK"), T("1")));

        var xml = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
              xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0"
              xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0">
              <office:body><office:spreadsheet>
                <table:table table:name="T">{rows}</table:table>
                <table:table table:name="KW 4">{rich}</table:table>
              </office:spreadsheet></office:body>
            </office:document-content>
            """;

        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        using (var w = new StreamWriter(zip.CreateEntry("content.xml").Open(), new UTF8Encoding(false)))
            w.Write(xml);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void ReadsWeekAndEmployees()
    {
        var plan = OdsPlanImporter.Read(BuildOds());

        Assert.Equal(new DateOnly(2026, 1, 12), plan.Monday);
        Assert.Equal(3, plan.Employees.Count);
        Assert.All(plan.Employees, e => Assert.Equal("Abteilung A", e.Department));

        var muster = plan.Employees[0];
        Assert.Equal(("Frau", "Muster"), (muster.Salutation, muster.LastName));
        Assert.Equal(AssignmentKind.Work, muster.Days[0].Kind);
        Assert.Equal(new TimeOnly(9, 30), muster.Days[0].Start);
        Assert.Equal(30, muster.Days[0].BreakMinutes);
        Assert.Equal(AssignmentKind.Vacation, muster.Days[1].Kind);
        Assert.Equal(AssignmentKind.Unplanned, muster.Days[2].Kind);
        Assert.Equal(AssignmentKind.Free, muster.Days[3].Kind);
        Assert.Equal("MO → Test", muster.Note);
    }

    [Fact]
    public void ParsesNameVariants()
    {
        var plan = OdsPlanImporter.Read(BuildOds());
        Assert.True(plan.Employees[1].IsTrainee);
        Assert.Equal("Beispiel", plan.Employees[1].LastName);
        Assert.Equal(AssignmentKind.School, plan.Employees[1].Days[0].Kind);

        var probe = plan.Employees[2];
        Assert.Equal(("N.", "Probe", "WS"), (probe.FirstName, probe.LastName, probe.Role));
    }

    [Fact]
    public void StopsAtCoverageRows() =>
        Assert.DoesNotContain(OdsPlanImporter.Read(BuildOds()).Employees, e => e.LastName.Contains("VK"));

    [Fact]
    public void ListsSheetsAndReadsChosenSheet()
    {
        var names = OdsPlanImporter.ListSheets(BuildOds());
        Assert.Equal(["T", "KW 4"], names);

        var plan = OdsPlanImporter.Read(BuildOds(), "KW 4");
        Assert.Equal("KW 4", plan.Sheet);
        Assert.Equal(new DateOnly(2026, 1, 19), plan.Monday);
        Assert.Single(plan.Employees);
    }

    [Fact]
    public void ReadsRichLayout_SollNotesAndImplicitBreak()
    {
        var plan = OdsPlanImporter.Read(BuildOds(), "KW 4");
        var e = plan.Employees[0];
        Assert.Equal(40, e.WeeklyHours);
        Assert.Equal("MI → Hinweis", e.Note);
        // Pause nicht angegeben, 10,5 h Spanne -> gesetzliche 45 Min
        Assert.Equal(AssignmentKind.Work, e.Days[0].Kind);
        Assert.Equal(45, e.Days[0].BreakMinutes);
        Assert.Equal(AssignmentKind.Through, e.Days[1].Kind);
        Assert.Equal(9.75, e.Days[1].NetHours);
    }

    [Fact]
    public void SkipsCheckRowsBeforeFirstSection()
    {
        var plan = OdsPlanImporter.Read(BuildOds(), "KW 4");
        Assert.DoesNotContain(plan.Employees, x => x.LastName.Contains("Check"));
    }

    [Fact]
    public void UnknownSheet_Throws() =>
        Assert.Throws<InvalidDataException>(() => OdsPlanImporter.Read(BuildOds(), "gibt es nicht"));

    [Fact]
    public void RejectsNonOds() =>
        Assert.ThrowsAny<Exception>(() => OdsPlanImporter.Read(new MemoryStream([1, 2, 3])));
}
