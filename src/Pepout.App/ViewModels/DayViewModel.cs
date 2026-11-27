using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class DayBar(DayViewModel vm, Employee employee, ShiftEntry entry) : ObservableObject
{
    public Employee Employee { get; } = employee;
    public ShiftEntry Entry { get; } = entry;
    public string Name => Employee.DisplayName;
    public string Text => ShiftParser.Format(Entry);

    [ObservableProperty] private bool _failing;

    partial void OnFailingChanged(bool value) => vm.Recompute();
}

/// <summary>Ein Tag als Zeitstrahl: wer ist wann da, wo ist es dünn, und was passiert bei einem Ausfall?</summary>
public partial class DayViewModel(WeekRepository weeks, IDbContextFactory<PepoutDbContext> dbFactory, BranchContext branch)
    : ObservableObject, IPage
{
    private static readonly CultureInfo De = new("de-DE");
    private WeekData _data = new([], [], new Dictionary<int, string>(), [], WeekExtras.Empty);

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] private DateTime _day = DateTime.Today;
    [ObservableProperty] private string _message = "";

    public DateOnly Date => DateOnly.FromDateTime(Day);
    public string Title => Date.ToString("dddd, dd. MMMM yyyy", De);
    public BranchConfig Config => branch.Config;

    public ObservableCollection<DayBar> Bars { get; } = [];
    public ObservableCollection<string> Absent { get; } = [];
    public ObservableCollection<CheckItem> Gaps { get; } = [];

    /// <summary>Anwesende je Halbstunde (ohne simulierte Ausfälle).</summary>
    public int[] Counts { get; private set; } = [];
    public int Min => branch.Config.MinStaff[VacationRules.DayIndex(Date)];

    public event Action? Rebuilt;

    partial void OnDayChanged(DateTime value) => _ = LoadAsync();

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand] private void PrevDay() => Day = Day.AddDays(-1);
    [RelayCommand] private void NextDay() => Day = Day.AddDays(1);
    [RelayCommand] private void Today() => Day = DateTime.Today;

    [RelayCommand]
    public async Task LoadAsync()
    {
        _data = await weeks.LoadAsync(branch.Id, WeekMath.MondayOf(Date));
        var byId = _data.Employees.ToDictionary(e => e.Id);

        Bars.Clear();
        foreach (var a in _data.Assignments.Where(a => a.Date == Date && a.IsWork).OrderBy(a => a.Start).ThenBy(a => byId[a.EmployeeId].LastName))
            Bars.Add(new DayBar(this, byId[a.EmployeeId], a.ToEntry()));

        Absent.Clear();
        foreach (var a in _data.Assignments.Where(a => a.Date == Date && a.ToEntry().IsAbsence).OrderBy(a => a.Kind))
            Absent.Add($"{byId[a.EmployeeId].DisplayName}: {ShiftParser.FormatPosting(a.ToEntry())}");

        Recompute();
    }

    public IReadOnlySet<int> FailingIds => Bars.Where(b => b.Failing).Select(b => b.Employee.Id).ToHashSet();

    private WeekContext Context()
    {
        var failing = FailingIds;
        var assignments = _data.Assignments.Where(a => !(a.Date == Date && failing.Contains(a.EmployeeId))).ToList();
        return new WeekContext(WeekMath.MondayOf(Date), branch.Config, _data.Employees, assignments, _data.Extras);
    }

    public void Recompute()
    {
        var ctx = Context();
        var byId = _data.Employees.ToDictionary(e => e.Id);
        var counts = SlotCoverage.Count(ctx.Monday, ctx.Assignments, byId, ctx.Config);
        Counts = counts[VacationRules.DayIndex(Date)];

        Gaps.Clear();
        foreach (var r in WeekChecker.Run(ctx).Where(r => r.Key is "staffing" or "cash" or "close" or "skills"))
            foreach (var i in r.Items.Where(i => i.Date == Date && i.Gap is not null)) Gaps.Add(i);

        OnPropertyChanged(nameof(Counts));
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
        if (ids.Count == 0) { Message = "Bitte zuerst bei den Personen „Ausfall“ ankreuzen."; return; }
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
