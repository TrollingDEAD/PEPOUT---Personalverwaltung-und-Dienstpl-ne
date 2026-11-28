using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.App.ViewModels;

public record CompareRow(string Label, string Current, string Previous, string Delta, Brush Brush);

public record BranchCompareRow(string Name, int People, string HoursPerPerson, string SickRate, string VacationRate, bool IsCurrent);

/// <summary>Vergleich: dieses Jahr gegen das Vorjahr im gleichen Zeitraum und die Filialen untereinander (Teil der Auswertung).</summary>
public partial class EvaluationViewModel
{
    private static readonly CultureInfo Cmp = CultureInfo.GetCultureInfo("de-DE");

    public ObservableCollection<CompareRow> CompareRows { get; } = [];
    public ObservableCollection<CompareRow> CompareDepartments { get; } = [];
    public ObservableCollection<BranchCompareRow> BranchRows { get; } = [];
    public ObservableCollection<StatChip> CompareKpis { get; } = [];
    public string CompareNote { get; private set; } = "";
    public bool HasBranchCompare => BranchRows.Count > 1;

    private record Totals(double Hours, int Work, int Sick, int Vacation, int Other, int Burden)
    {
        public int Counted => Work + Sick + Vacation + Other;
        public double SickRate => Counted == 0 ? 0 : 100.0 * Sick / Counted;
        public double VacationRate => Counted == 0 ? 0 : 100.0 * Vacation / Counted;
    }

    private static Totals Sum(IEnumerable<ShiftAssignment> items, BranchConfig cfg)
    {
        double hours = 0;
        int work = 0, sick = 0, vac = 0, other = 0, burden = 0;
        foreach (var a in items)
        {
            if (a.IsWork)
            {
                hours += a.ToEntry().NetHours;
                work++;
                if (a.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || ShiftClassifier.Classify(a.ToEntry(), cfg) == ShiftClass.Late) burden++;
            }
            else if (a.Kind == AssignmentKind.Sick) sick++;
            else if (a.Kind == AssignmentKind.Vacation) vac++;
            else if (a.Kind is AssignmentKind.School or AssignmentKind.Seminar) other++;
        }
        return new Totals(hours, work, sick, vac, other, burden);
    }

    private static string Pct(double now, double before) => before == 0 ? (now == 0 ? "–" : "neu") : $"{(now - before) / before * 100:+0;-0;0} %";

    private static Brush DeltaBrush(double now, double before, bool? higherIsBetter)
    {
        if (higherIsBetter is null || Math.Abs(now - before) < 0.0001) return Palette.Mid;
        return (now > before) == higherIsBetter ? Palette.Ok : Palette.Warn;
    }

    private async Task BuildCompareAsync(IReadOnlyList<Employee> employees, DateOnly today, BranchConfig cfg)
    {
        var thisStart = new DateOnly(today.Year, 1, 1);
        var lastStart = thisStart.AddYears(-1);
        var lastEnd = today.AddYears(-1);

        var current = await weeks.LoadRangeActualAsync(branch.Id, thisStart, today);
        var previous = await weeks.LoadRangeActualAsync(branch.Id, lastStart, lastEnd);
        var now = Sum(current, cfg);
        var before = Sum(previous, cfg);

        CompareRows.Clear();
        void Row(string label, double a, double b, string format, bool? good, string suffix = "")
            => CompareRows.Add(new CompareRow(label, a.ToString(format, Cmp) + suffix, b.ToString(format, Cmp) + suffix, Pct(a, b), DeltaBrush(a, b, good)));
        Row("Gearbeitete Stunden", now.Hours, before.Hours, "N0", null, " Std");
        Row("Krankheitstage", now.Sick, before.Sick, "N0", false);
        Row("Krankenquote", now.SickRate, before.SickRate, "0.0", false, " %");
        Row("Urlaubstage genommen", now.Vacation, before.Vacation, "N0", null);
        Row("Spät- und Wochenenddienste", now.Burden, before.Burden, "N0", null);

        // je Abteilung: Stunden und Krankenquote
        CompareDepartments.Clear();
        var byEmployee = employees.ToDictionary(e => e.Id);
        foreach (var dept in employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct())
        {
            bool In(ShiftAssignment a) => byEmployee.TryGetValue(a.EmployeeId, out var e) && (e.Department?.Name ?? "Ohne Abteilung") == dept;
            var n = Sum(current.Where(In), cfg);
            var b = Sum(previous.Where(In), cfg);
            if (n.Counted == 0 && b.Counted == 0) continue;
            CompareDepartments.Add(new CompareRow(dept, $"{n.Hours.ToString("N0", Cmp)} Std · {n.SickRate.ToString("0.0", Cmp)} % krank", $"{b.Hours.ToString("N0", Cmp)} Std · {b.SickRate.ToString("0.0", Cmp)} % krank",
                Pct(n.Hours, b.Hours), DeltaBrush(n.SickRate, b.SickRate, false)));
        }

        // Filialen untereinander (dieses Jahr bis heute)
        BranchRows.Clear();
        var weeksElapsed = Math.Max(1, (today.DayNumber - thisStart.DayNumber) / 7.0);
        foreach (var b in branch.Branches)
        {
            var staff = b.Id == branch.Id ? employees : await weeks.LoadEmployeesAsync(b.Id);
            var data = b.Id == branch.Id ? current : await weeks.LoadRangeActualAsync(b.Id, thisStart, today);
            var t = Sum(data, b.Config);
            var people = Math.Max(1, staff.Count(e => e.WeeklyHours > 0));
            BranchRows.Add(new BranchCompareRow(b.Name, staff.Count, (t.Hours / people / weeksElapsed).ToString("0.0", Cmp) + " Std", t.SickRate.ToString("0.0", Cmp) + " %", t.VacationRate.ToString("0.0", Cmp) + " %", b.Id == branch.Id));
        }
        OnPropertyChanged(nameof(HasBranchCompare));

        CompareNote = $"Zeitraum 01.01.–{today:dd.MM.} {today.Year} gegen 01.01.–{lastEnd:dd.MM.} {lastStart.Year}. Gebuchte Ist-Zeiten zählen vor dem Plan; geplante Zukunft ist nicht enthalten.";
        OnPropertyChanged(nameof(CompareNote));
        CompareKpis.Clear();
        CompareKpis.Add(new StatChip("Stunden", Pct(now.Hours, before.Hours), DeltaBrush(now.Hours, before.Hours, null)));
        CompareKpis.Add(new StatChip("Krankenquote", Pct(now.SickRate, before.SickRate), DeltaBrush(now.SickRate, before.SickRate, false)));
        CompareKpis.Add(new StatChip("Urlaub", Pct(now.Vacation, before.Vacation), Palette.Mid));
    }
}
