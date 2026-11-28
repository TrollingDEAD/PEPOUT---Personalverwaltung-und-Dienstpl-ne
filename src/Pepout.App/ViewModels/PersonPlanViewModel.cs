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

public record YearMonthRow(string Month, int WorkDays, string Hours, int Vacation, int Sick, int Other, int Sundays, int Holidays, bool IsTotal = false);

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
    [ObservableProperty] private string _message = "";

    // ---- Jahresübersicht
    [ObservableProperty] private int _mode;               // 0 Plan, 1 Jahr
    [ObservableProperty] private int _year = DateTime.Today.Year;
    public ObservableCollection<YearMonthRow> YearRows { get; } = [];
    public ObservableCollection<StatChip> YearStats { get; } = [];

    partial void OnModeChanged(int value) { if (value == 1) _ = LoadYearAsync(); }
    partial void OnYearChanged(int value) { if (Mode == 1) _ = LoadYearAsync(); }
    [RelayCommand] private void SetMode(string mode) => Mode = int.Parse(mode);
    [RelayCommand] private void PrevYear() => Year--;
    [RelayCommand] private void NextYear() => Year++;

    private async Task LoadYearAsync()
    {
        YearRows.Clear();
        YearStats.Clear();
        if (SelectedEmployee is null) return;
        var emp = SelectedEmployee;
        var cfg = branch.Config;
        var from = new DateOnly(Year, 1, 1);
        var to = new DateOnly(Year, 12, 31);
        var mine = (await weeks.LoadRangeActualAsync(branch.Id, from, to)).Where(a => a.EmployeeId == emp.Id).ToList();
        var holidays = HolidayCalendar.For(Year, cfg.State);

        double totalHours = 0;
        int tWork = 0, tVac = 0, tSick = 0, tOther = 0, tSun = 0, tHol = 0;
        for (var m = 1; m <= 12; m++)
        {
            var inMonth = mine.Where(a => a.Date.Month == m).ToList();
            var work = inMonth.Where(a => a.IsWork).ToList();
            var hours = work.Sum(a => a.ToEntry().NetHours);
            var vac = inMonth.Count(a => a.Kind == AssignmentKind.Vacation);
            var sick = inMonth.Count(a => a.Kind == AssignmentKind.Sick);
            var other = inMonth.Count(a => a.Kind is AssignmentKind.School or AssignmentKind.Seminar);
            var sun = work.Count(a => a.Date.DayOfWeek == DayOfWeek.Sunday);
            var hol = work.Count(a => holidays.ContainsKey(a.Date));
            YearRows.Add(new YearMonthRow(De.DateTimeFormat.GetMonthName(m), work.Count, hours == 0 ? "" : hours.ToString("0.0", De), vac, sick, other, sun, hol));
            totalHours += hours; tWork += work.Count; tVac += vac; tSick += sick; tOther += other; tSun += sun; tHol += hol;
        }
        YearRows.Add(new YearMonthRow("Gesamt", tWork, totalHours.ToString("0.0", De), tVac, tSick, tOther, tSun, tHol, IsTotal: true));

        var today = DateOnly.FromDateTime(DateTime.Today);
        var account = HourAccounts.Compute([emp], mine, today, cfg).FirstOrDefault();
        var sundays = Enumerable.Range(0, 366).Select(i => from.AddDays(i)).TakeWhile(d => d.Year == Year).Count(d => d.DayOfWeek == DayOfWeek.Sunday);
        var freeSundays = sundays - tSun;
        var rest = emp.VacationDays - tVac;

        YearStats.Add(new StatChip("Urlaub", $"{tVac} von {emp.VacationDays} Tagen", rest < 0 ? Palette.Error : rest <= 3 ? Palette.Warn : Palette.Ok));
        YearStats.Add(new StatChip("Krank", $"{tSick} Tage", tSick > 20 ? Palette.Warn : Palette.Mid));
        YearStats.Add(new StatChip("Freie Sonntage", $"{freeSundays} von {sundays}", freeSundays >= cfg.MinFreeSundays ? Palette.Ok : Palette.Error));
        if (account is not null)
            YearStats.Add(new StatChip("Stundenkonto", $"{(account.Balance > 0 ? "+" : "")}{account.Balance.ToString("0.0", De)} Std",
                account.Level == AccountLevel.Alert ? Palette.Error : account.Level == AccountLevel.Warning ? Palette.Warn : Palette.Ok));
        YearStats.Add(new StatChip("Gearbeitet", $"{totalHours.ToString("0", De)} Std", Palette.Mid));
    }

    public ObservableCollection<Employee> Employees { get; } = [];
    public ObservableCollection<PersonWeek> Weeks { get; } = [];
    public ObservableCollection<StatChip> Stats { get; } = [];
    public string[] DayHeads { get; } = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];
    public BranchConfig Config => branch.Config;
    public event Action? Rebuilt;

    partial void OnSelectedEmployeeChanged(Employee? value)
    {
        _ = LoadPlanAsync();
        if (Mode == 1) _ = LoadYearAsync();
    }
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

    private System.Windows.UIElement ExportElement() => Mode == 1 ? Views.PersonPlanPrint.BuildYear(this) : Views.PersonPlanPrint.Build(this);

    /// <summary>Speichert den angezeigten Zeitraum als Bild (PNG), z. B. zum Verschicken.</summary>
    [RelayCommand]
    private void SaveImage()
    {
        if (SelectedEmployee is null || (Mode == 0 && Weeks.Count == 0)) return;
        var name = string.Concat(SelectedEmployee.DisplayName.Where(char.IsLetterOrDigit));
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Bild (*.png)|*.png", FileName = $"Dienstplan_{name}_KW{WeekMath.IsoWeek(From)}.png" };
        if (dlg.ShowDialog() != true) return;
        Services.ImageExport.SavePng(Services.ImageExport.Render(ExportElement()), dlg.FileName);
        Message = "Bild gespeichert.";
    }

    /// <summary>Speichert den angezeigten Zeitraum als PDF (A4 quer).</summary>
    [RelayCommand]
    private void SavePdf()
    {
        if (SelectedEmployee is null || (Mode == 0 && Weeks.Count == 0)) return;
        var name = string.Concat(SelectedEmployee.DisplayName.Where(char.IsLetterOrDigit));
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "PDF (*.pdf)|*.pdf", FileName = $"Dienstplan_{name}_{(Mode == 1 ? Year.ToString() : "KW" + WeekMath.IsoWeek(From))}.pdf" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            Services.PdfExport.Save(ExportElement(), dlg.FileName, a3: false, landscape: true, $"Einzelplan {SelectedEmployee.DisplayName}");
            Message = $"PDF gespeichert: {dlg.FileName}";
        }
        catch (Exception ex) { Message = "PDF konnte nicht erstellt werden: " + ex.Message; }
    }

    /// <summary>Exportiert den Plan als Kalenderdatei (.ics) zum Einlesen in Handy-Kalender oder Outlook.</summary>
    [RelayCommand]
    private async Task SaveCalendarAsync()
    {
        if (SelectedEmployee is null) return;
        var name = string.Concat(SelectedEmployee.DisplayName.Where(char.IsLetterOrDigit));
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Kalenderdatei (*.ics)|*.ics", FileName = $"Dienstplan_{name}.ics" };
        if (dlg.ShowDialog() != true) return;
        var from = Mode == 1 ? new DateOnly(Year, 1, 1) : From;
        var to = Mode == 1 ? new DateOnly(Year, 12, 31) : From.AddDays(7 * WeekCount - 1);
        var list = (await weeks.LoadRangeAsync(branch.Id, from, to)).Where(a => a.EmployeeId == SelectedEmployee.Id).ToList();
        System.IO.File.WriteAllText(dlg.FileName, Pepout.Core.Planning.CalendarExport.Build(SelectedEmployee, list, branch.Current.Name), new System.Text.UTF8Encoding(false));
        Message = $"Kalenderdatei gespeichert ({list.Count} Einträge): {dlg.FileName}";
    }

    /// <summary>Legt den Plan als Bild in die Zwischenablage, damit er direkt in Chat oder Mail eingefügt werden kann.</summary>
    [RelayCommand]
    private void CopyImage()
    {
        if (SelectedEmployee is null || (Mode == 0 && Weeks.Count == 0)) return;
        System.Windows.Clipboard.SetImage(Services.ImageExport.Render(ExportElement()));
        Message = "Bild liegt in der Zwischenablage – jetzt in Chat oder Mail einfügen.";
    }

    /// <summary>Druckt den angezeigten Zeitraum auf A4 quer, z. B. für ein Mitarbeitergespräch.</summary>
    [RelayCommand]
    private void Print()
    {
        if (SelectedEmployee is null || (Mode == 0 && Weeks.Count == 0)) return;
        printer.Print(ExportElement, $"Einzelplan {SelectedEmployee.DisplayName}",
            System.Printing.PageMediaSizeName.ISOA4, System.Printing.PageOrientation.Landscape);
    }

    /// <summary>Zeigt den Einzelplan einer bestimmten Person (z. B. aus der Befehlspalette).</summary>
    public async Task ShowEmployeeAsync(int employeeId)
    {
        if (Employees.Count == 0) await OnShownAsync();
        SelectedEmployee = Employees.FirstOrDefault(e => e.Id == employeeId) ?? SelectedEmployee;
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
