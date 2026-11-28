using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class DayBar(DayViewModel vm, Employee employee, ShiftEntry entry, string section, int sectionIndex, bool hasCash, bool hasClose)
    : ObservableObject
{
    public Employee Employee { get; } = employee;
    public ShiftEntry Entry { get; } = entry;
    public string Section { get; } = section;
    public int SectionIndex { get; } = sectionIndex;
    public bool HasCash { get; } = hasCash;
    public bool HasClose { get; } = hasClose;
    public string Name => Employee.DisplayName;
    public string Initial => string.IsNullOrWhiteSpace(Employee.LastName) ? "?" : Employee.LastName.Trim()[..1].ToUpperInvariant();
    public string Text => ShiftParser.FormatPosting(Entry);
    public string Hours => Entry.NetHours.ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + " Std";

    public string Tip => $"{Name}\n{Text}  ·  Pause {Entry.BreakMinutes} Min  ·  {Hours} netto" +
                         (HasCash ? "\nKann Kasse" : "") + (HasClose ? "\nKann Kassenabschluss" : "") +
                         "\nKlick: Ausfall simulieren";

    [ObservableProperty] private bool _failing;

    partial void OnFailingChanged(bool value) => vm.Recompute();
}

/// <summary>Ein Tag der Woche zum schnellen Umschalten.</summary>
public record DayChip(string Label, string Sub, Brush Status, bool IsSelected, ICommand Select);

public record StatChip(string Label, string Value, Brush Status);

public record AbsentLine(string Name, string Reason, Brush Chip);

public record AvailableLine(string Name, string Note);

/// <summary>
/// Ein Tag als Zeitstrahl: wer ist wann da, wo ist es dünn, wer kann Kasse und Abschluss, und was passiert bei einem Ausfall?
/// Das Ausfall-Szenario ist reine Simulation und wird erst auf Wunsch gespeichert.
/// </summary>
public partial class DayViewModel(WeekRepository weeks, IDbContextFactory<PepoutDbContext> dbFactory, BranchContext branch)
    : ObservableObject, IPage, IPeriodNavigation
{
    private static readonly CultureInfo De = new("de-DE");
    private WeekData _data = new([], [], new Dictionary<int, string>(), [], WeekExtras.Empty);
    private bool _suppress;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title)), NotifyPropertyChangedFor(nameof(SubTitle)), NotifyPropertyChangedFor(nameof(IsToday))]
    private DateTime _day = DateTime.Today;

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _hasFailing;
    [ObservableProperty] private string _scenario = "";
    [ObservableProperty] private bool _isClosed;
    [ObservableProperty] private bool _showAvailable;

    public DateOnly Date => DateOnly.FromDateTime(Day);
    public bool IsToday => Date == DateOnly.FromDateTime(DateTime.Today);
    public string Title => Date.ToString("dddd, dd. MMMM yyyy", De);

    public string SubTitle
    {
        get
        {
            var parts = new List<string> { $"KW {WeekMath.IsoWeek(Date)}" };
            if (HolidayCalendar.For(Date.Year, branch.Config.State).TryGetValue(Date, out var h)) parts.Add(h);
            if (branch.Config.ProfileFor(Date) is { Closed: true } closedProfile && !parts.Any()) parts.Add(closedProfile.Label ?? "Ruhetag");
            else if (branch.Config.ProfileFor(Date).Label is { } special) parts.Add(special);
            return string.Join("  ·  ", parts);
        }
    }

    public BranchConfig Config => branch.Config;
    public int DayIndex => VacationRules.DayIndex(Date);

    public ObservableCollection<DayBar> Bars { get; } = [];
    public ObservableCollection<DayChip> WeekDays { get; } = [];
    public ObservableCollection<StatChip> Stats { get; } = [];
    public ObservableCollection<CheckItem> Gaps { get; } = [];
    public ObservableCollection<AbsentLine> Absent { get; } = [];
    public ObservableCollection<AvailableLine> Available { get; } = [];
    public ObservableCollection<StatChip> Mix { get; } = [];

    /// <summary>Anwesende Verkaufskräfte je Halbstunde (ohne simulierte Ausfälle).</summary>
    public int[] Counts { get; private set; } = [];

    /// <summary>Je Halbstunde: ist jemand mit der Kassen-Fähigkeit da? Null, wenn die Filiale keine Kassenprüfung nutzt.</summary>
    public bool[]? CashPresent { get; private set; }

    public int Min => branch.Config.ProfileFor(Date) is { Closed: false } p ? p.MinStaff : 0;

    public event Action? Rebuilt;

    /// <summary>Wunsch, die Woche dieses Tages im Wochenplan zu öffnen.</summary>
    public event Action<DateOnly>? OpenPlanRequested;

    [RelayCommand] private void OpenPlan() => OpenPlanRequested?.Invoke(Date);

    partial void OnDayChanged(DateTime value)
    {
        if (!_suppress) _ = LoadAsync();
    }

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand] private void PrevDay() => Day = Day.AddDays(-1);
    [RelayCommand] private void NextDay() => Day = Day.AddDays(1);
    [RelayCommand] private void Today() => Day = DateTime.Today;
    void IPeriodNavigation.Earlier() => PrevDay();
    void IPeriodNavigation.Later() => NextDay();
    void IPeriodNavigation.Today() => Today();

    [RelayCommand]
    private void ResetScenario()
    {
        _suppress = true;
        foreach (var b in Bars) b.Failing = false;
        _suppress = false;
        Recompute();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var monday = WeekMath.MondayOf(Date);
        _data = await weeks.LoadAsync(branch.Id, monday);
        var cfg = branch.Config;
        var cash = FindSkill(cfg.CashSkill);
        var close = FindSkill(cfg.CloseSkill);
        var byId = _data.Employees.ToDictionary(e => e.Id);

        // Reihenfolge der Abteilungen wie im Wochenplan
        var sectionOrder = _data.Employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct().ToList();

        Bars.Clear();
        var work = _data.Assignments.Where(a => a.Date == Date && a.IsWork).ToList();
        foreach (var a in work
                     .OrderBy(a => sectionOrder.IndexOf(byId[a.EmployeeId].Department?.Name ?? "Ohne Abteilung"))
                     .ThenBy(a => a.Start).ThenBy(a => byId[a.EmployeeId].LastName))
        {
            var e = byId[a.EmployeeId];
            var section = e.Department?.Name ?? "Ohne Abteilung";
            Bars.Add(new DayBar(this, e, a.ToEntry(), section, sectionOrder.IndexOf(section),
                cash is not null && _data.Extras.Has(e.Id, cash.Id), close is not null && _data.Extras.Has(e.Id, close.Id)));
        }

        // Wer ist abwesend, wer wäre verfügbar?
        Absent.Clear();
        foreach (var a in _data.Assignments.Where(a => a.Date == Date && a.ToEntry().IsAbsence).OrderBy(a => a.Kind))
            Absent.Add(new AbsentLine(byId[a.EmployeeId].DisplayName, ShiftParser.FormatPosting(a.ToEntry()), Palette.For(a.ToEntry(), cfg)));

        Available.Clear();
        var workingIds = work.Select(a => a.EmployeeId).ToHashSet();
        var absentIds = _data.Assignments.Where(a => a.Date == Date && a.ToEntry().IsAbsence).Select(a => a.EmployeeId).ToHashSet();
        var closed = cfg.ProfileFor(Date).Closed;
        ShowAvailable = !closed && work.Count > 0;   // an Ruhetagen und ungeplanten Tagen wäre die Liste nur Lärm
        foreach (var e in ShowAvailable
                     ? _data.Employees.Where(e => e.Department is { CountsAsSales: true } && !workingIds.Contains(e.Id) && !absentIds.Contains(e.Id))
                     : [])
        {
            var entry = _data.Assignments.FirstOrDefault(a => a.EmployeeId == e.Id && a.Date == Date);
            var wish = WishRules.Evaluate(e.Id, Date, new ShiftEntry(AssignmentKind.Work, cfg.OpenFrom, cfg.OpenFrom.AddHours(8), 30), cfg,
                _data.Extras.WishDays, _data.Extras.WishDates);
            if (wish.Hard is not null) continue;   // "nicht verfügbar" ist nicht verfügbar
            Available.Add(new AvailableLine(e.DisplayName,
                entry is null ? (e.WeeklyHours <= 0 ? "Aushilfe auf Abruf" : "nicht eingeplant") : "frei / Gleitzeit"));
        }

        // Wochenleiste mit Ampel je Tag
        var weekResults = WeekChecker.Run(new WeekContext(monday, cfg, _data.Employees, _data.Assignments, _data.Extras, _data.Before));
        WeekDays.Clear();
        for (var i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i);
            var dayGaps = weekResults.Where(r => r.Key is "staffing" or "cash" or "close" or "skills").SelectMany(r => r.Items).Count(it => it.Date == date);
            var anyWork = _data.Assignments.Any(a => a.Date == date && a.IsWork);
            Brush status = !cfg.SalesDays[i] || !anyWork ? Palette.Mid : dayGaps > 0 ? Palette.Error : Palette.Ok;
            var target = date;
            WeekDays.Add(new DayChip(date.ToString("ddd", De), date.ToString("dd.", De), status, date == Date,
                new RelayCommand(() => Day = target.ToDateTime(TimeOnly.MinValue))));
        }

        OnPropertyChanged(nameof(SubTitle));
        OnPropertyChanged(nameof(Config));
        OnPropertyChanged(nameof(DayIndex));
        Recompute();
    }

    private Skill? FindSkill(string name) =>
        string.IsNullOrWhiteSpace(name) ? null : _data.Extras.Skills.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public IReadOnlySet<int> FailingIds => Bars.Where(b => b.Failing).Select(b => b.Employee.Id).ToHashSet();

    private WeekContext Context()
    {
        var failing = FailingIds;
        var assignments = _data.Assignments.Where(a => !(a.Date == Date && failing.Contains(a.EmployeeId))).ToList();
        return new WeekContext(WeekMath.MondayOf(Date), branch.Config, _data.Employees, assignments, _data.Extras, _data.Before);
    }

    public void Recompute()
    {
        if (_suppress) return;
        var cfg = branch.Config;
        var ctx = Context();
        var byId = _data.Employees.ToDictionary(e => e.Id);
        var slots = SlotCoverage.Slots(cfg);
        var idx = DayIndex;
        IsClosed = cfg.ProfileFor(Date).Closed;

        Counts = SlotCoverage.Count(ctx.Monday, ctx.Assignments, byId, cfg)[idx];

        var cash = FindSkill(cfg.CashSkill);
        if (cash is null) CashPresent = null;
        else
        {
            var cashWork = ctx.Assignments.Where(a => a.Date == Date && a.IsWork && ctx.X.Has(a.EmployeeId, cash.Id)).ToList();
            CashPresent = [.. slots.Select(s => cashWork.Any(a => SlotCoverage.Covers(a, s)))];
        }

        // Lücken des Tages (ggf. mit simulierten Ausfällen)
        Gaps.Clear();
        foreach (var r in WeekChecker.Run(ctx).Where(r => r.Key is "staffing" or "cash" or "close" or "skills"))
            foreach (var i in r.Items.Where(i => i.Date == Date && i.Gap is not null)) Gaps.Add(i);

        // Kennzahlen
        var present = Bars.Count(b => !b.Failing);
        var lowest = Counts.Length == 0 ? 0 : Counts.Min();
        Stats.Clear();
        if (IsClosed)
        {
            Stats.Add(new StatChip("Ruhetag", "geschlossen", Palette.Mid));
            Stats.Add(new StatChip("Abwesend", Absent.Count.ToString(), Palette.Mid));
        }
        else
        {
        Stats.Add(new StatChip("Im Dienst", present.ToString(), present > 0 ? Palette.Ok : Palette.Mid));
        if (Min > 0)
            Stats.Add(new StatChip("Tiefste Besetzung", $"{lowest} / {Min}", lowest < Min ? Palette.Error : Palette.Ok));
        Stats.Add(new StatChip("Lücken", Gaps.Count.ToString(), Gaps.Count == 0 ? Palette.Ok : Palette.Error));
        if (CashPresent is not null && Min > 0)
        {
            var noCash = CashPresent.Count(c => !c);
            Stats.Add(new StatChip("Kasse", noCash == 0 ? "durchgehend" : $"{noCash} Halbstd. offen", noCash == 0 ? Palette.Ok : Palette.Error));
        }
        Stats.Add(new StatChip("Abwesend", Absent.Count.ToString(), Palette.Mid));
        }

        // Schichtverteilung
        var c = CoverageCalculator.For(Date, ctx.Assignments, byId, cfg);
        Mix.Clear();
        Mix.Add(new StatChip("Früh", c.Early.ToString(), Palette.Early));
        Mix.Add(new StatChip("Mittel", c.Mid.ToString(), Palette.Mid));
        Mix.Add(new StatChip("Spät", c.Late.ToString(), Palette.Late));

        var failing = Bars.Count(b => b.Failing);
        HasFailing = failing > 0;
        Scenario = failing == 0 ? "" :
            $"Ausfall-Szenario: {string.Join(", ", Bars.Where(b => b.Failing).Select(b => b.Name))} – " +
            (Gaps.Count == 0 ? "die Besetzung hält." : $"{Gaps.Count} Lücke(n) entstehen.");

        OnPropertyChanged(nameof(Counts));
        OnPropertyChanged(nameof(CashPresent));
        OnPropertyChanged(nameof(Min));
        Rebuilt?.Invoke();
    }

    public IReadOnlyList<Candidate> FindReplacements(Gap gap) => ReplacementFinder.Find(gap, Context(), FailingIds);

    public async Task AssignAsync(Candidate c, DateOnly date)
    {
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var a = await db.Assignments.FirstOrDefaultAsync(x => x.EmployeeId == c.Employee.Id && x.Date == date);
            if (a is null) db.Assignments.Add(a = new ShiftAssignment { EmployeeId = c.Employee.Id, Date = date });
            a.Apply(c.Proposed);
            await db.SaveChangesAsync();
        }
        Message = $"{c.Employee.DisplayName} eingeplant: {ShiftParser.Format(c.Proposed)}";
        await LoadAsync();
    }

    /// <summary>Macht den simulierten Ausfall real: trägt die markierten Personen für diesen Tag als krank ein.</summary>
    [RelayCommand]
    private async Task ApplyFailureAsync()
    {
        var ids = FailingIds;
        if (ids.Count == 0) { Message = "Bitte zuerst eine Person im Zeitstrahl anklicken."; return; }
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            foreach (var id in ids)
            {
                var a = await db.Assignments.FirstOrDefaultAsync(x => x.EmployeeId == id && x.Date == Date);
                if (a is null) db.Assignments.Add(a = new ShiftAssignment { EmployeeId = id, Date = Date });
                a.Apply(new ShiftEntry(AssignmentKind.Sick));
            }
            await db.SaveChangesAsync();
        }
        Message = $"{ids.Count} Person(en) für {Date:dd.MM.} als krank eingetragen.";
        await LoadAsync();
    }
}
