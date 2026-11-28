using Pepout.App.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public enum TimeState { None, Open, Match, Deviation, Absence }

/// <summary>Ein Tag einer Person: Plan, Buchungen und daraus der Status.</summary>
public class TimeCell(TimeRow row, DateOnly date, ShiftEntry plan, List<TimeBooking> bookings, BranchConfig config)
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static Brush Tint(byte a, byte r, byte g, byte b) { var br = new SolidColorBrush(Color.FromArgb(a, r, g, b)); br.Freeze(); return br; }
    private static readonly Brush MatchTint = Tint(0x40, 0x4C, 0xB8, 0x6A), DeviationTint = Tint(0x59, 0xE3, 0xA3, 0x3B);

    public TimeRow Row { get; } = row;
    public DateOnly Date { get; } = date;
    public ShiftEntry Plan { get; } = plan;
    public List<TimeBooking> Bookings { get; } = bookings;

    public bool PlanIsWork => Plan.HasTimes;
    public double PlanHours => Plan.HasTimes ? Plan.NetHours : 0;
    public double ActualHours => Bookings.Sum(b => b.NetHours);

    public TimeState State =>
        Bookings.Count > 0 ? (Math.Abs(ActualHours - PlanHours) < 0.01 && PlanIsWork ? TimeState.Match : TimeState.Deviation)
        : PlanIsWork ? TimeState.Open
        : Plan.IsAbsence ? TimeState.Absence : TimeState.None;

    public Brush Background => State switch
    {
        TimeState.Match => MatchTint, TimeState.Deviation => DeviationTint, TimeState.Absence => Palette.For(Plan, config), _ => Brushes.Transparent,
    };

    public string Main => State switch
    {
        TimeState.Match or TimeState.Deviation => ActualHours.ToString("0.0#", De) + " h",
        TimeState.Open => PlanHours.ToString("0.0#", De) + " h",
        TimeState.Absence => ShiftParser.Format(Plan),
        _ => "",
    };

    public string Sub => State switch
    {
        TimeState.Match or TimeState.Deviation => string.Join(" · ", Bookings.Select(b => $"{b.Start:HH\\:mm}–{b.End:HH\\:mm}")),
        TimeState.Open => "offen",
        _ => "",
    };

    public double Opacity => State == TimeState.Open ? 0.6 : 1;

    public string Tip => State switch
    {
        TimeState.Deviation => $"Plan {PlanHours.ToString("0.0#", De)} h, gebucht {ActualHours.ToString("0.0#", De)} h ({(ActualHours - PlanHours > 0 ? "+" : "")}{(ActualHours - PlanHours).ToString("0.0#", De)})",
        TimeState.Match => "Entspricht dem Plan",
        TimeState.Open => $"Geplant {ShiftParser.Format(Plan)} – noch nichts gebucht",
        _ => "",
    };
}

public partial class TimeRow(Employee employee, string section, int sectionIndex) : ObservableObject
{
    public Employee Employee { get; } = employee;
    public string Title => Employee.DisplayName;
    public string Section { get; } = section;
    public int SectionIndex { get; } = sectionIndex;
    public string Initial => string.IsNullOrWhiteSpace(Employee.LastName) ? "?" : Employee.LastName.Trim()[..1].ToUpperInvariant();
    public string SubText => Employee.WeeklyHours > 0 ? $"Soll {Employee.WeeklyHours:0.#} Std" : "Aushilfe auf Abruf";
    public TimeCell[] Cells { get; set; } = [];
    public string ActualText { get; set; } = "";
    public string PlanText { get; set; } = "";
    public string DeltaText { get; set; } = "";
    public Brush DeltaBrush { get; set; } = Palette.Ok;
    public int OpenDays { get; set; }
}

/// <summary>Eine bearbeitbare Buchungszeile im Tageseditor.</summary>
public partial class BookingItem : ObservableObject
{
    [ObservableProperty] private string _startText = "";
    [ObservableProperty] private string _endText = "";
    [ObservableProperty] private string _breakText = "";
    [ObservableProperty] private string _note = "";
}

/// <summary>Zeiterfassung: tatsächlich gearbeitete Zeiten (Ist) je Tag, mehrere Buchungen pro Tag möglich. Standard ist der Plan, erfasst werden nur Abweichungen.</summary>
public partial class TimeTrackingViewModel(WeekRepository weeks, IDbContextFactory<PepoutDbContext> dbFactory, BranchContext branch) : ObservableObject, IPage, IPeriodNavigation
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    [ObservableProperty] private DateOnly _monday = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today));
    [ObservableProperty] private string _message = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection), nameof(NoSelection), nameof(EditorTitle), nameof(EditorPlan))] private TimeCell? _selected;

    public ObservableCollection<TimeRow> Rows { get; } = [];
    public ObservableCollection<StatChip> Stats { get; } = [];
    public ObservableCollection<BookingItem> Items { get; } = [];
    public string[] DayHeads { get; } = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];
    public event Action? Rebuilt;

    public string Title => $"KW {WeekMath.IsoWeek(Monday)} · {Monday:dd.MM.} – {Monday.AddDays(6):dd.MM.yyyy}";
    public bool HasSelection => Selected is not null;
    public bool NoSelection => Selected is null;
    public string EditorTitle => Selected is null ? "Tag wählen" : $"{Selected.Row.Title} · {DayHeads[Selected.Date.DayNumber - Monday.DayNumber]} {Selected.Date:dd.MM.}";
    public string EditorPlan => Selected is null ? "" : Selected.PlanIsWork || Selected.Plan.IsAbsence ? $"Plan: {ShiftParser.Format(Selected.Plan)}" : "Im Plan nicht eingetragen";

    partial void OnMondayChanged(DateOnly value) { OnPropertyChanged(nameof(Title)); Selected = null; _ = LoadAsync(); }

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand] private void PrevWeek() => Monday = Monday.AddDays(-7);
    [RelayCommand] private void NextWeek() => Monday = Monday.AddDays(7);
    [RelayCommand] private void ThisWeek() => Monday = WeekMath.MondayOf(DateOnly.FromDateTime(DateTime.Today));
    void IPeriodNavigation.Earlier() => PrevWeek();
    void IPeriodNavigation.Later() => NextWeek();
    void IPeriodNavigation.Today() => ThisWeek();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var keep = Selected is null ? (int?)null : Selected.Row.Employee.Id;
        var keepDay = Selected?.Date;
        var data = await weeks.LoadAsync(branch.Id, Monday);
        var bookings = await weeks.LoadBookingsAsync(branch.Id, Monday, Monday.AddDays(6));
        var cfg = branch.Config;
        var sections = data.Employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct().ToList();

        Rows.Clear();
        double actualAll = 0, planAll = 0;
        var open = 0;
        foreach (var e in data.Employees)
        {
            var name = e.Department?.Name ?? "Ohne Abteilung";
            var row = new TimeRow(e, name, sections.IndexOf(name));
            row.Cells = Enumerable.Range(0, 7).Select(d =>
            {
                var date = Monday.AddDays(d);
                var plan = data.Assignments.FirstOrDefault(a => a.EmployeeId == e.Id && a.Date == date)?.ToEntry() ?? ShiftEntry.Unplanned;
                var list = bookings.Where(b => b.EmployeeId == e.Id && b.Date == date).ToList();
                return new TimeCell(row, date, plan, list, cfg);
            }).ToArray();

            var planEntries = row.Cells.Select(c => c.Plan).Where(p => p.Kind != AssignmentKind.Unplanned).ToList();
            var actualEntries = row.Cells.SelectMany(c => c.Bookings.Count > 0 ? c.Bookings.Select(b => b.ToEntry()) : c.Plan.Kind == AssignmentKind.Unplanned ? [] : [c.Plan]).ToList();
            var planH = WeekHours.Calculate(planEntries, e.WeeklyHours);
            var actH = WeekHours.Calculate(actualEntries, e.WeeklyHours);
            var diff = actH - planH;
            row.PlanText = planH == 0 ? "" : planH.ToString("0.0", De);
            row.ActualText = actH == 0 ? "" : actH.ToString("0.0", De);
            row.DeltaText = Math.Abs(diff) < 0.05 ? "" : (diff > 0 ? "+" : "") + diff.ToString("0.0", De);
            row.DeltaBrush = Math.Abs(diff) <= 0.25 ? Palette.Ok : Math.Abs(diff) <= 1 ? Palette.Warn : Palette.Error;
            row.OpenDays = row.Cells.Count(c => c.State == TimeState.Open);
            actualAll += actH; planAll += planH; open += row.OpenDays;
            Rows.Add(row);
        }

        var total = actualAll - planAll;
        Stats.Clear();
        Stats.Add(new StatChip("Ist", $"{actualAll.ToString("0.0", De)} Std", Palette.Mid));
        Stats.Add(new StatChip("Plan", $"{planAll.ToString("0.0", De)} Std", Palette.Mid));
        Stats.Add(new StatChip("Differenz", (total > 0 ? "+" : "") + total.ToString("0.0", De) + " Std", Math.Abs(total) <= 0.25 ? Palette.Ok : Palette.Warn));
        Stats.Add(new StatChip("Offene Tage", open.ToString(), open == 0 ? Palette.Ok : Palette.Warn));

        Selected = keep is { } id && keepDay is { } day ? Rows.FirstOrDefault(r => r.Employee.Id == id)?.Cells.FirstOrDefault(c => c.Date == day) : null;
        FillEditor();
        Rebuilt?.Invoke();
    }

    public void Select(TimeCell cell)
    {
        Selected = cell;
        FillEditor();
        Message = "";
        Rebuilt?.Invoke();
    }

    private void FillEditor()
    {
        Items.Clear();
        if (Selected is null) return;
        foreach (var b in Selected.Bookings)
            Items.Add(new BookingItem { StartText = $"{b.Start:HH\\:mm}", EndText = $"{b.End:HH\\:mm}", BreakText = b.BreakMinutes.ToString(), Note = b.Note });
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(EditorPlan));
    }

    private static bool TryTime(string s, out TimeOnly t)
    {
        s = (s ?? "").Trim().Replace('.', ':').Replace(',', ':');
        if (s.Length > 0 && !s.Contains(':')) s = s.Length <= 2 ? s + ":00" : s.Insert(s.Length - 2, ":");
        return TimeOnly.TryParseExact(s, ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out t);
    }

    [RelayCommand]
    private void AddBooking()
    {
        if (Selected is null) return;
        var plan = Selected.Plan;
        Items.Add(plan.HasTimes && Items.Count == 0
            ? new BookingItem { StartText = $"{plan.Start:HH\\:mm}", EndText = $"{plan.End:HH\\:mm}", BreakText = plan.BreakMinutes.ToString() }
            : new BookingItem());
    }

    [RelayCommand]
    private void RemoveBooking(BookingItem? item)
    {
        if (item is not null) Items.Remove(item);
    }

    /// <summary>Übernimmt die Plan-Zeit als Buchung.</summary>
    [RelayCommand]
    private void TakePlan()
    {
        if (Selected is null || !Selected.Plan.HasTimes) { Message = "Für diesen Tag ist keine Arbeitszeit geplant."; return; }
        var p = Selected.Plan;
        Items.Clear();
        Items.Add(new BookingItem { StartText = $"{p.Start:HH\\:mm}", EndText = $"{p.End:HH\\:mm}", BreakText = p.BreakMinutes.ToString() });
    }

    /// <summary>Speichert alle Buchungen des gewählten Tages. Leere Liste löscht die Buchungen (es gilt wieder der Plan).</summary>
    [RelayCommand]
    private async Task SaveDayAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        if (Selected is null) return;
        var parsed = new List<TimeBooking>();
        var n = 0;
        foreach (var item in Items)
        {
            n++;
            if (!TryTime(item.StartText, out var s) || !TryTime(item.EndText, out var e)) { Message = $"Buchung {n}: Zeit nicht lesbar. Beispiel: 9:30 und 18:00."; return; }
            var span = new ShiftEntry(AssignmentKind.Work, s, e).Span;
            int brk;
            if (string.IsNullOrWhiteSpace(item.BreakText)) brk = BreakRules.Default(span);
            else if (!int.TryParse(item.BreakText.Trim(), out brk) || brk < 0) { Message = $"Buchung {n}: Pause bitte in Minuten angeben."; return; }
            parsed.Add(new TimeBooking { EmployeeId = Selected.Row.Employee.Id, Date = Selected.Date, Start = s, End = e, BreakMinutes = brk, Note = item.Note.Trim() });
        }

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var id = Selected.Row.Employee.Id;
            var date = Selected.Date;
            db.TimeBookings.RemoveRange(await db.TimeBookings.Where(b => b.EmployeeId == id && b.Date == date).ToListAsync());
            db.TimeBookings.AddRange(parsed);
            await db.SaveChangesAsync();
        }
        Message = parsed.Count == 0 ? "Buchungen gelöscht – es gilt wieder der Plan." : $"Gespeichert: {parsed.Sum(b => b.NetHours).ToString("0.0#", De)} Std netto.";
        await LoadAsync();
    }

    /// <summary>Alle offenen Plan-Arbeitstage der Woche als gebucht übernehmen. Abweichungen danach einzeln korrigieren.</summary>
    [RelayCommand]
    private async Task CloseWeekAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        var open = Rows.SelectMany(r => r.Cells).Where(c => c.State == TimeState.Open).ToList();
        if (open.Count == 0) { Message = "Nichts offen – alle geplanten Tage sind gebucht."; return; }
        var ask = Dialogs.Show($"{open.Count} offene Tage mit den Plan-Zeiten als gearbeitet buchen?\nAbweichungen kannst du danach einzeln ändern.",
            "Woche abschließen", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            foreach (var c in open)
                db.TimeBookings.Add(new TimeBooking { EmployeeId = c.Row.Employee.Id, Date = c.Date, Start = c.Plan.Start!.Value, End = c.Plan.End!.Value, BreakMinutes = c.Plan.BreakMinutes });
            await db.SaveChangesAsync();
        }
        Message = $"{open.Count} Tage übernommen.";
        await LoadAsync();
    }

    /// <summary>Wochenliste als CSV zum Übertragen in die Firmensoftware (Excel-tauglich, Semikolon).</summary>
    [RelayCommand]
    private void ExportCsv()
    {
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"Zeiten_KW{WeekMath.IsoWeek(Monday)}_{Monday:yyyy}.csv" };
        if (dlg.ShowDialog() != true) return;
        var sb = new StringBuilder("Name;Datum;Beginn;Ende;Pause (Min);Netto (Std);Bemerkung\r\n");
        foreach (var row in Rows)
            foreach (var c in row.Cells)
                foreach (var b in c.Bookings)
                    sb.Append($"{row.Title};{c.Date:dd.MM.yyyy};{b.Start:HH\\:mm};{b.End:HH\\:mm};{b.BreakMinutes};{b.NetHours.ToString("0.00", De)};{b.Note.Replace(';', ',')}\r\n");
        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
        Message = $"Exportiert: {dlg.FileName}";
    }
}
