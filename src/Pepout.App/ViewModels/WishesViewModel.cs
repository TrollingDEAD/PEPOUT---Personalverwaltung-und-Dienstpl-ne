using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public class WishCell(WishesViewModel vm, int employeeId, int weekday, WishKind? kind)
{
    private WishKind? _kind = kind;

    public string Label
    {
        get => WishesViewModel.ToLabel(_kind);
        set
        {
            var k = WishesViewModel.FromLabel(value);
            if (k == _kind) return;
            _kind = k;
            _ = vm.SaveDayAsync(employeeId, weekday, k);
        }
    }
}

public class WishRow(Employee employee)
{
    public Employee Employee { get; } = employee;
    public string Title => Employee.DisplayName;
    public WishCell[] Cells { get; set; } = [];
}

public class WishDateRow(WishDate wish)
{
    public WishDate Wish { get; } = wish;
    public string Period => Wish.From == Wish.To ? $"{Wish.From:dd.MM.yyyy}" : $"{Wish.From:dd.MM.yyyy} – {Wish.To:dd.MM.yyyy}";
    public string Kind => Wish.Kind == WishDateKind.Unavailable ? "nicht verfügbar" : "Wunsch frei";
    public string Note => Wish.Note;
}

/// <summary>Wünsche und Verfügbarkeit: feste Wochentage und einzelne Zeiträume. Der Wochen-Check markiert Verstöße, der Einspring-Vorschlag meidet "nicht verfügbar".</summary>
public partial class WishesViewModel(IDbContextFactory<PepoutDbContext> dbFactory, WeekRepository weeks, BranchContext branch) : ObservableObject, IPage
{
    public static IReadOnlyList<string> Labels { get; } = ["", "frei", "nur Früh", "nur Spät", "nicht verfügbar"];
    public static IReadOnlyList<string> DateKinds { get; } = ["nicht verfügbar", "Wunsch frei"];

    public static string ToLabel(WishKind? k) => k switch
    {
        WishKind.Free => "frei", WishKind.OnlyEarly => "nur Früh", WishKind.OnlyLate => "nur Spät", WishKind.Unavailable => "nicht verfügbar", _ => "",
    };

    public static WishKind? FromLabel(string? s) => s switch
    {
        "frei" => WishKind.Free, "nur Früh" => WishKind.OnlyEarly, "nur Spät" => WishKind.OnlyLate, "nicht verfügbar" => WishKind.Unavailable, _ => null,
    };

    public ObservableCollection<WishRow> Rows { get; } = [];
    public ObservableCollection<WishDateRow> Dates { get; } = [];

    [ObservableProperty] private WishRow? _selectedRow;
    [ObservableProperty] private WishDateRow? _selectedDate;
    [ObservableProperty] private DateTime _formFrom = DateTime.Today;
    [ObservableProperty] private DateTime _formTo = DateTime.Today;
    [ObservableProperty] private string _formKind = DateKinds[0];
    [ObservableProperty] private string _formNote = "";
    [ObservableProperty] private string _message = "";

    partial void OnSelectedRowChanged(WishRow? value) => _ = LoadDatesAsync();

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        await using var db = await dbFactory.CreateDbContextAsync();
        var ids = employees.Select(e => e.Id).ToList();
        var days = await db.WishDays.AsNoTracking().Where(w => ids.Contains(w.EmployeeId)).ToListAsync();
        var keep = SelectedRow?.Employee.Id;

        Rows.Clear();
        foreach (var e in employees)
        {
            var row = new WishRow(e);
            row.Cells = Enumerable.Range(0, 7).Select(d => new WishCell(this, e.Id, d, days.FirstOrDefault(w => w.EmployeeId == e.Id && w.Weekday == d)?.Kind)).ToArray();
            Rows.Add(row);
        }
        SelectedRow = Rows.FirstOrDefault(r => r.Employee.Id == keep) ?? Rows.FirstOrDefault();
    }

    public async Task SaveDayAsync(int employeeId, int weekday, WishKind? kind)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var existing = await db.WishDays.FirstOrDefaultAsync(w => w.EmployeeId == employeeId && w.Weekday == weekday);
        if (kind is null) { if (existing is not null) db.WishDays.Remove(existing); }
        else
        {
            if (existing is null) db.WishDays.Add(existing = new WishDay { EmployeeId = employeeId, Weekday = weekday });
            existing.Kind = kind.Value;
        }
        await db.SaveChangesAsync();
    }

    private async Task LoadDatesAsync()
    {
        Dates.Clear();
        if (SelectedRow is null) return;
        await using var db = await dbFactory.CreateDbContextAsync();
        var list = await db.WishDates.AsNoTracking().Where(w => w.EmployeeId == SelectedRow.Employee.Id).OrderBy(w => w.From).ToListAsync();
        foreach (var w in list) Dates.Add(new WishDateRow(w));
    }

    [RelayCommand]
    private async Task AddDateAsync()
    {
        if (SelectedRow is null) { Message = "Bitte links eine Person wählen."; return; }
        var from = DateOnly.FromDateTime(FormFrom);
        var to = DateOnly.FromDateTime(FormTo);
        if (to < from) { Message = "„Bis“ liegt vor „Von“."; return; }
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.WishDates.Add(new WishDate
            {
                EmployeeId = SelectedRow.Employee.Id, From = from, To = to, Note = FormNote.Trim(),
                Kind = FormKind == "Wunsch frei" ? WishDateKind.WishFree : WishDateKind.Unavailable,
            });
            await db.SaveChangesAsync();
        }
        FormNote = "";
        Message = "";
        await LoadDatesAsync();
    }

    [RelayCommand]
    private async Task DeleteDateAsync()
    {
        if (SelectedDate is null) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.WishDates.Remove(await db.WishDates.FirstAsync(w => w.Id == SelectedDate.Wish.Id));
            await db.SaveChangesAsync();
        }
        await LoadDatesAsync();
    }
}
