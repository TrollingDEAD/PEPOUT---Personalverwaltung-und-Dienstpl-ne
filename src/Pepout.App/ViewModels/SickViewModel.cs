using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public class SickRow(string name, string initial, string department, int sectionIndex, int[] months)
{
    public string Name { get; } = name;
    public string Initial { get; } = initial;
    public string Department { get; } = department;
    public int SectionIndex { get; } = sectionIndex;
    public int[] Months { get; } = months;
    public int Total => Months.Sum();
}

/// <summary>Eine Säule im Monatsdiagramm.</summary>
public record MonthBar(string Label, int Value, double Height);

/// <summary>Krankenstand je Person und Monat, abgeleitet aus den Plan-Einträgen "KRANK". Enthält Gesundheitsdaten.</summary>
public partial class SickViewModel(WeekRepository weeks, BranchContext branch) : ObservableObject, IPage
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private const double ChartHeight = 120;

    [ObservableProperty] private int _year = DateTime.Today.Year;
    [ObservableProperty] private int _totalDays;

    public ObservableCollection<SickRow> Rows { get; } = [];
    public ObservableCollection<string> CurrentlySick { get; } = [];
    public ObservableCollection<StatChip> Stats { get; } = [];
    public ObservableCollection<MonthBar> MonthBars { get; } = [];
    public ObservableCollection<SickRow> Ranking { get; } = [];
    public int[] MonthTotals { get; private set; } = new int[12];
    public int MaxCell { get; private set; }

    public event Action? Rebuilt;

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand] private Task PrevYearAsync() { Year--; return LoadAsync(); }
    [RelayCommand] private Task NextYearAsync() { Year++; return LoadAsync(); }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        var all = (await weeks.LoadRangeAsync(branch.Id, new DateOnly(Year, 1, 1), new DateOnly(Year, 12, 31))).ToList();
        var data = all.Where(a => a.Kind == AssignmentKind.Sick).ToList();
        var sections = employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct().ToList();

        Rows.Clear();
        foreach (var e in employees)
        {
            var months = new int[12];
            foreach (var a in data.Where(a => a.EmployeeId == e.Id)) months[a.Date.Month - 1]++;
            if (months.Sum() == 0) continue;
            var dept = e.Department?.Name ?? "Ohne Abteilung";
            var initial = string.IsNullOrWhiteSpace(e.LastName) ? "?" : e.LastName.Trim()[..1].ToUpperInvariant();
            Rows.Add(new SickRow(e.DisplayName, initial, dept, sections.IndexOf(dept), months));
        }
        TotalDays = data.Count;
        MonthTotals = Enumerable.Range(0, 12).Select(m => Rows.Sum(r => r.Months[m])).ToArray();
        MaxCell = Rows.Count == 0 ? 0 : Rows.Max(r => r.Months.Max());

        var peak = Math.Max(1, MonthTotals.Max());
        MonthBars.Clear();
        for (var m = 0; m < 12; m++)
            MonthBars.Add(new MonthBar(De.DateTimeFormat.GetAbbreviatedMonthName(m + 1).TrimEnd('.'), MonthTotals[m], MonthTotals[m] == 0 ? 2 : Math.Max(6, ChartHeight * MonthTotals[m] / peak)));

        Ranking.Clear();
        foreach (var r in Rows.OrderByDescending(r => r.Total).Take(5)) Ranking.Add(r);

        var today = DateOnly.FromDateTime(DateTime.Today);
        CurrentlySick.Clear();
        foreach (var a in data.Where(a => a.Date == today))
            if (employees.FirstOrDefault(e => e.Id == a.EmployeeId) is { } emp) CurrentlySick.Add(emp.DisplayName);

        // Krankenquote: Krankheitstage im Verhältnis zu allen belegten Tagen (Arbeit + Abwesenheit)
        var counted = all.Count(a => a.Kind is not (AssignmentKind.Unplanned or AssignmentKind.Free));
        var quote = counted == 0 ? 0 : 100.0 * data.Count / counted;
        var active = employees.Count(e => e.WeeklyHours > 0);
        var perPerson = active == 0 ? 0 : (double)data.Count / active;

        Stats.Clear();
        Stats.Add(new StatChip("Krankheitstage", data.Count.ToString(), Palette.Mid));
        Stats.Add(new StatChip("Krankenquote", $"{quote.ToString("0.0", De)} %", quote == 0 ? Palette.Ok : quote < 5 ? Palette.Ok : quote < 8 ? Palette.Warn : Palette.Error));
        Stats.Add(new StatChip("Ø je Person", $"{perPerson.ToString("0.0", De)} Tage", Palette.Mid));
        Stats.Add(new StatChip("Heute krank", CurrentlySick.Count.ToString(), CurrentlySick.Count == 0 ? Palette.Ok : Palette.Warn));

        OnPropertyChanged(nameof(MonthTotals));
        Rebuilt?.Invoke();
    }
}
