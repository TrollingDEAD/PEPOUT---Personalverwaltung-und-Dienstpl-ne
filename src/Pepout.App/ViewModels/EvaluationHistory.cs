using System.Collections.ObjectModel;
using System.Globalization;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.App.ViewModels;

/// <summary>Eine Person im Wochenverlauf: Stunden je Kalenderwoche des Jahres.</summary>
public class HistoryRow(Employee employee, string section, int sectionIndex, double[] hours, bool[] hasData)
{
    public Employee Employee { get; } = employee;
    public string Name => Employee.DisplayName;
    public string Section { get; } = section;
    public int SectionIndex { get; } = sectionIndex;
    public double[] Hours { get; } = hours;
    public bool[] HasData { get; } = hasData;
    public double Soll => Employee.WeeklyHours;
    public double Total => Hours.Sum();
}

/// <summary>Wochenverlauf: Stunden je Person und Kalenderwoche über das ganze Jahr (Teil der Auswertung).</summary>
public partial class EvaluationViewModel
{
    public ObservableCollection<StatChip> HistoryKpis { get; } = [];
    public ObservableCollection<HistoryRow> HistoryRows { get; } = [];
    public IReadOnlyList<DateOnly> HistoryWeeks { get; private set; } = [];
    public int HistoryYear { get; private set; }
    public DateOnly HistoryToday { get; private set; }
    public event Action? HistoryRebuilt;

    private void BuildHistory(IReadOnlyList<Employee> employees, IReadOnlyList<ShiftAssignment> year, DateOnly today, BranchConfig cfg, Func<Employee, int> section)
    {
        var first = WeekMath.MondayOf(new DateOnly(today.Year, 1, 4));   // KW 1 enthält den 4. Januar
        var weeksList = new List<DateOnly>();
        for (var m = first; ISOWeek.GetYear(m.AddDays(3).ToDateTime(TimeOnly.MinValue)) == today.Year; m = m.AddDays(7)) weeksList.Add(m);
        HistoryWeeks = weeksList;
        HistoryYear = today.Year;
        HistoryToday = today;

        var warn = Math.Max(0.5, cfg.WeekDiffWarn);
        var byEmployee = year.GroupBy(a => a.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
        var thisMonday = WeekMath.MondayOf(today);

        HistoryRows.Clear();
        double sumHours = 0;
        var cells = 0;
        var over = 0;
        var under = 0;
        var evaluated = new HashSet<DateOnly>();

        foreach (var e in employees)
        {
            var list = byEmployee.GetValueOrDefault(e.Id) ?? [];
            var hours = new double[weeksList.Count];
            var has = new bool[weeksList.Count];
            for (var w = 0; w < weeksList.Count; w++)
            {
                var from = weeksList[w];
                var to = from.AddDays(6);
                var entries = list.Where(a => a.Date >= from && a.Date <= to && a.Kind != AssignmentKind.Unplanned).Select(a => a.ToEntry()).ToList();
                if (entries.Count == 0) continue;
                has[w] = true;
                hours[w] = WeekHours.Calculate(entries, e.WeeklyHours);

                if (from <= thisMonday && e.WeeklyHours > 0)
                {
                    evaluated.Add(from);
                    sumHours += hours[w];
                    cells++;
                    var d = hours[w] - e.WeeklyHours;
                    if (d > warn) over++;
                    else if (d < -warn) under++;
                }
            }
            if (has.Any(h => h)) HistoryRows.Add(new HistoryRow(e, e.Department?.Name ?? "Ohne Abteilung", section(e), hours, has));
        }

        HistoryKpis.Clear();
        HistoryKpis.Add(new StatChip("Wochen mit Daten", evaluated.Count.ToString(), Palette.Mid));
        HistoryKpis.Add(new StatChip("Ø Stunden je Woche", cells == 0 ? "–" : (sumHours / cells).ToString("0.0", CultureInfo.GetCultureInfo("de-DE")), Palette.Mid));
        HistoryKpis.Add(new StatChip("Über Soll", over.ToString(), over == 0 ? Palette.Ok : Palette.Warn));
        HistoryKpis.Add(new StatChip("Unter Soll", under.ToString(), under == 0 ? Palette.Ok : Palette.Warn));
        HistoryRebuilt?.Invoke();
    }
}
