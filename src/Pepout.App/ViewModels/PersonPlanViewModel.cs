using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public class PersonDay(DateOnly date, ShiftEntry entry, Brush background, bool isHoliday, string? holidayName)
{
    public DateOnly Date { get; } = date;
    public ShiftEntry Entry { get; } = entry;
    public Brush Background { get; } = background;
    public bool IsHoliday { get; } = isHoliday;
    public string? HolidayName { get; } = holidayName;
    public string Text => Entry.Kind == AssignmentKind.Unplanned ? "" : ShiftParser.Format(Entry);
    public string Hours => Entry.HasTimes ? Entry.NetHours.ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + " h" : "";
}

public class PersonWeek(DateOnly monday, PersonDay[] days, string sumText, string deltaText, Brush deltaBrush)
{
    public DateOnly Monday { get; } = monday;
    public PersonDay[] Days { get; } = days;
    public string Label => $"KW {WeekMath.IsoWeek(Monday)}";
    public string Range => $"{Monday:dd.MM.} – {Monday.AddDays(6):dd.MM.}";
    public string SumText { get; } = sumText;
    public string DeltaText { get; } = deltaText;
    public Brush DeltaBrush { get; } = deltaBrush;
}

/// <summary>Einzelplan: der Dienstplan einer Person über mehrere Wochen, zum Besprechen und Abstimmen.</summary>
public partial class PersonPlanViewModel(WeekRepository weeks, BranchContext branch, PlanViewModel plan, Services.PrintService printer) : ObservableObject, IPage, IPeriodNavigation
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    [ObservableProperty] private Employee? _selectedEmployee;
    [ObservableProperty] private DateOnly _from = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today));
    [ObservableProperty] private int _weekCount = 6;
    [ObservableProperty] private string _title = "";

    public ObservableCollection<Employee> Employees { get; } = [];
    public ObservableCollection<PersonWeek> Weeks { get; } = [];
    public ObservableCollection<StatChip> Stats { get; } = [];
    public string[] DayHeads { get; } = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];
    public BranchConfig Config => branch.Config;
    public event Action? Rebuilt;

    partial void OnSelectedEmployeeChanged(Employee? value) => _ = LoadPlanAsync();
    partial void OnFromChanged(DateOnly value) => _ = LoadPlanAsync();
    partial void OnWeekCountChanged(int value) => _ = LoadPlanAsync();

    [RelayCommand] private void Earlier() => From = From.AddDays(-7 * Math.Max(1, WeekCount - 1));
    [RelayCommand] private void Later() => From = From.AddDays(7 * Math.Max(1, WeekCount - 1));
    [RelayCommand] private void Today() => From = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today));
    void IPeriodNavigation.Earlier() => Earlier();
    void IPeriodNavigation.Later() => Later();
    void IPeriodNavigation.Today() => Today();
    [RelayCommand] private void SetCount(string n) => WeekCount = int.Parse(n);

    [RelayCommand]
    private void OpenInPlan(PersonWeek? week)
    {
        if (week is null) return;
        plan.Monday = week.Monday;
        if (SelectedEmployee is not null) plan.Filter = SelectedEmployee.DisplayName;
        OpenPlanRequested?.Invoke();
    }

    public event Action? OpenPlanRequested;

    /// <summary>Druckt den angezeigten Zeitraum auf A4 quer, z. B. für ein Mitarbeitergespräch.</summary>
    [RelayCommand]
    private void Print()
    {
        if (SelectedEmployee is null || Weeks.Count == 0) return;
        printer.Print(() => Views.PersonPlanPrint.Build(this), $"Einzelplan {SelectedEmployee.DisplayName}",
            System.Printing.PageMediaSizeName.ISOA4, System.Printing.PageOrientation.Landscape);
    }

    public async Task OnShownAsync()
    {
        var keep = SelectedEmployee?.Id;
        var list = await weeks.LoadEmployeesAsync(branch.Id);
        Employees.Clear();
        foreach (var e in list) Employees.Add(e);
        SelectedEmployee = Employees.FirstOrDefault(e => e.Id == keep) ?? Employees.FirstOrDefault();
        if (SelectedEmployee is not null && SelectedEmployee.Id == keep) await LoadPlanAsync();
    }

    private async Task LoadPlanAsync()
    {
        Weeks.Clear();
        Stats.Clear();
        if (SelectedEmployee is null) { Rebuilt?.Invoke(); return; }
        var emp = SelectedEmployee;
        var end = From.AddDays(7 * WeekCount - 1);
        Title = $"{emp.DisplayName} · KW {WeekMath.IsoWeek(From)} bis KW {WeekMath.IsoWeek(end)}";

        var all = await weeks.LoadRangeAsync(branch.Id, From, end);
        var mine = all.Where(a => a.EmployeeId == emp.Id).ToDictionary(a => a.Date);
        var cfg = branch.Config;
        var warn = Math.Max(0.5, cfg.WeekDiffWarn);
        var holidays = HolidayCalendar.For(From.Year, cfg.State).Concat(end.Year != From.Year ? HolidayCalendar.For(end.Year, cfg.State) : [])
            .ToDictionary(k => k.Key, k => k.Value);

        double hours = 0;
        int workDays = 0, weekendDays = 0, vacation = 0, sick = 0, free = 0;

        for (var w = 0; w < WeekCount; w++)
        {
            var monday = From.AddDays(7 * w);
            var days = new PersonDay[7];
            var entries = new List<ShiftEntry>();
            for (var d = 0; d < 7; d++)
            {
                var date = monday.AddDays(d);
                var entry = mine.TryGetValue(date, out var a) ? a.ToEntry() : ShiftEntry.Unplanned;
                if (entry.Kind != AssignmentKind.Unplanned) entries.Add(entry);
                var holiday = holidays.GetValueOrDefault(date);
                days[d] = new PersonDay(date, entry, Palette.For(entry, cfg), holiday is not null, holiday);

                if (entry.HasTimes) { workDays++; if (d >= 5) weekendDays++; }
                if (entry.Kind == AssignmentKind.Vacation) vacation++;
                if (entry.Kind == AssignmentKind.Sick) sick++;
                if (entry.Kind == AssignmentKind.Free) free++;
            }

            var h = WeekHours.Calculate(entries, emp.WeeklyHours);
            hours += h;
            var diff = h - emp.WeeklyHours;
            Weeks.Add(new PersonWeek(monday, days,
                entries.Count == 0 ? "" : emp.WeeklyHours > 0 ? $"{h.ToString("0.0", De)} / {emp.WeeklyHours:0.#}" : h.ToString("0.0", De),
                emp.WeeklyHours <= 0 || entries.Count == 0 ? "" : (diff > 0 ? "+" : "") + diff.ToString("0.0", De),
                Math.Abs(diff) <= warn ? Palette.Ok : Math.Abs(diff) <= warn * 2.5 ? Palette.Warn : Palette.Error));
        }

        Stats.Add(new StatChip("Stunden", hours.ToString("0.0", De), Palette.Mid));
        Stats.Add(new StatChip("Arbeitstage", workDays.ToString(), Palette.Mid));
        Stats.Add(new StatChip("Wochenende", weekendDays.ToString(), weekendDays == 0 ? Palette.Ok : Palette.Mid));
        if (vacation > 0) Stats.Add(new StatChip("Urlaub", $"{vacation} Tage", Palette.Mid));
        if (sick > 0) Stats.Add(new StatChip("Krank", $"{sick} Tage", Palette.Warn));
        Rebuilt?.Invoke();
    }
}
