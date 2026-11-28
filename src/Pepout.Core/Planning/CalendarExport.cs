using System.Text;
using Pepout.Core.Models;

namespace Pepout.Core.Planning;

/// <summary>Dienstplan einer Person als Kalenderdatei (.ics) für Handy oder Outlook. Zeiten ohne Zeitzone, also so, wie sie im Plan stehen.</summary>
public static class CalendarExport
{
    public static string Build(Employee employee, IEnumerable<ShiftAssignment> assignments, string branchName, DateTime? stamp = null)
    {
        var now = (stamp ?? DateTime.UtcNow).ToUniversalTime();
        var sb = new StringBuilder();
        void Line(string s)
        {
            // Zeilen höchstens 75 Zeichen, Fortsetzung mit Leerzeichen (RFC 5545)
            while (s.Length > 74) { sb.Append(s.AsSpan(0, 74)).Append("\r\n "); s = s[74..]; }
            sb.Append(s).Append("\r\n");
        }
        static string Esc(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\n", "\\n");
        static string Local(DateTime d) => d.ToString("yyyyMMdd'T'HHmmss");

        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//PEPOUT//Dienstplan//DE");
        Line("CALSCALE:GREGORIAN");
        Line($"X-WR-CALNAME:{Esc($"Dienstplan {employee.DisplayName}")}");

        foreach (var a in assignments.Where(a => a.EmployeeId == employee.Id).OrderBy(a => a.Date))
        {
            var entry = a.ToEntry();
            string? summary = null;
            if (entry.HasTimes) summary = entry.Kind == AssignmentKind.Through ? "Dienst (durch)" : "Dienst";
            else if (entry.Kind == AssignmentKind.Vacation) summary = "Urlaub";
            else if (entry.Kind == AssignmentKind.Free) summary = "Frei";
            else if (entry.Kind == AssignmentKind.School) summary = "Schule";
            else if (entry.Kind == AssignmentKind.Seminar) summary = "Seminar";
            if (summary is null) continue;   // Krank und Ungeplantes gehören nicht in einen geteilten Kalender

            Line("BEGIN:VEVENT");
            Line($"UID:pepout-{employee.Id}-{a.Date:yyyyMMdd}@pepout");
            Line($"DTSTAMP:{now:yyyyMMdd'T'HHmmss'Z'}");
            if (entry.HasTimes)
            {
                var start = a.Date.ToDateTime(entry.Start!.Value);
                var end = start + entry.Span;
                Line($"DTSTART:{Local(start)}");
                Line($"DTEND:{Local(end)}");
                Line($"SUMMARY:{Esc(summary)} {entry.Start:HH\\:mm}–{entry.End:HH\\:mm}");
                Line($"DESCRIPTION:{Esc($"Pause {entry.BreakMinutes} Min, netto {entry.NetHours:0.0} Std")}");
                Line($"LOCATION:{Esc(branchName)}");
            }
            else
            {
                Line($"DTSTART;VALUE=DATE:{a.Date:yyyyMMdd}");
                Line($"DTEND;VALUE=DATE:{a.Date.AddDays(1):yyyyMMdd}");
                Line($"SUMMARY:{Esc(summary)}");
                Line("TRANSP:TRANSPARENT");
            }
            Line("END:VEVENT");
        }
        Line("END:VCALENDAR");
        return sb.ToString();
    }
}
