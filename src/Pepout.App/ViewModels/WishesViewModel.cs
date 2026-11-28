using Pepout.App.Services;
using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class WishCell(WishesViewModel vm, int employeeId, int weekday, WishKind? kind) : ObservableObject
{
    private static readonly Brush UnavailableTint = Frozen(0x66, 0xF0, 0x60, 0x5A);
    private static Brush Frozen(byte a, byte r, byte g, byte b) { var br = new SolidColorBrush(Color.FromArgb(a, r, g, b)); br.Freeze(); return br; }

    private WishKind? _kind = kind;
    public WishKind? Kind => _kind;
    public string Label => WishesViewModel.ToLabel(_kind);
    public string ShortLabel => _kind switch { WishKind.Free => "frei", WishKind.OnlyEarly => "Früh", WishKind.OnlyLate => "Spät", WishKind.Unavailable => "nicht da", _ => "" };
    public Brush Background => _kind switch
    {
        WishKind.Free => Palette.Free, WishKind.OnlyEarly => Palette.Early, WishKind.OnlyLate => Palette.Late, WishKind.Unavailable => UnavailableTint, _ => Brushes.Transparent,
    };

    public void Set(WishKind? k)
    {
        if (!Pepout.App.Services.CurrentUser.CanEdit || k == _kind) return;
        _kind = k;
        OnPropertyChanged(nameof(Label)); OnPropertyChanged(nameof(ShortLabel)); OnPropertyChanged(nameof(Background));
        _ = vm.SaveDayAsync(employeeId, weekday, k);
    }

    /// <summary>Klick: leer → frei → nur Früh → nur Spät → nicht verfügbar → leer.</summary>
    public void Cycle() => Set(_kind switch
    {
        null => WishKind.Free, WishKind.Free => WishKind.OnlyEarly, WishKind.OnlyEarly => WishKind.OnlyLate, WishKind.OnlyLate => WishKind.Unavailable, _ => null,
    });
}

public partial class WishRow(Employee employee, string section, int sectionIndex) : ObservableObject
{
    public Employee Employee { get; } = employee;
    public string Title => Employee.DisplayName;
    public string Section { get; } = section;
    public int SectionIndex { get; } = sectionIndex;
    public WishCell[] Cells { get; set; } = [];
    public string Initial => string.IsNullOrWhiteSpace(Employee.LastName) ? "?" : Employee.LastName.Trim()[..1].ToUpperInvariant();
    public int Count => Cells.Count(c => c.Kind is not null);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Highlight))] private bool _isSelected;
    public Brush Highlight => IsSelected ? Palette.AccentTint(0.14) : Brushes.Transparent;
}

public class WishDateRow(WishDate wish)
{
    public WishDate Wish { get; } = wish;
    public string Period => Wish.From == Wish.To ? $"{Wish.From:dd.MM.yyyy}" : $"{Wish.From:dd.MM.yyyy} – {Wish.To:dd.MM.yyyy}";
    public bool IsUnavailable => Wish.Kind == WishDateKind.Unavailable;
    public string Kind => IsUnavailable ? "nicht verfügbar" : "Wunsch frei";
    public Brush KindBrush => IsUnavailable ? Palette.Error : Palette.Ok;
    public string Note => Wish.Note;
    public bool HasNote => !string.IsNullOrWhiteSpace(Wish.Note);
    public int Days => Wish.To.DayNumber - Wish.From.DayNumber + 1;
    public string DaysText => Days == 1 ? "1 Tag" : $"{Days} Tage";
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

    public string[] DayHeads { get; } = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];
    public ObservableCollection<WishRow> Rows { get; } = [];
    public ObservableCollection<WishDateRow> Dates { get; } = [];
    public event Action? Rebuilt;

    [ObservableProperty] private WishRow? _selectedRow;
    [ObservableProperty] private DateTime _formFrom = DateTime.Today;
    [ObservableProperty] private DateTime _formTo = DateTime.Today;
    [ObservableProperty] private string _formKind = DateKinds[0];
    [ObservableProperty] private string _formNote = "";
    [ObservableProperty] private string _message = "";

    public string PanelTitle => SelectedRow is null ? "Zeiträume" : $"Zeiträume · {SelectedRow.Title}";

    partial void OnSelectedRowChanged(WishRow? oldValue, WishRow? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;
        OnPropertyChanged(nameof(PanelTitle));
        _ = LoadDatesAsync();
    }

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var employees = await weeks.LoadEmployeesAsync(branch.Id);
        await using var db = await dbFactory.CreateDbContextAsync();
        var ids = employees.Select(e => e.Id).ToList();
        var days = await db.WishDays.AsNoTracking().Where(w => ids.Contains(w.EmployeeId)).ToListAsync();
        var keep = SelectedRow?.Employee.Id;
        var sections = employees.Select(e => e.Department?.Name ?? "Ohne Abteilung").Distinct().ToList();

        Rows.Clear();
        foreach (var e in employees)
        {
            var name = e.Department?.Name ?? "Ohne Abteilung";
            var row = new WishRow(e, name, sections.IndexOf(name));
            row.Cells = Enumerable.Range(0, 7).Select(d => new WishCell(this, e.Id, d, days.FirstOrDefault(w => w.EmployeeId == e.Id && w.Weekday == d)?.Kind)).ToArray();
            Rows.Add(row);
        }
        SelectedRow = null;
        SelectedRow = Rows.FirstOrDefault(r => r.Employee.Id == keep) ?? Rows.FirstOrDefault();
        Rebuilt?.Invoke();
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
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        if (SelectedRow is null) { Message = "Bitte zuerst links eine Person wählen."; return; }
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
    private async Task DeleteDateAsync(WishDateRow? row)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        if (row is null) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.WishDates.Remove(await db.WishDates.FirstAsync(w => w.Id == row.Wish.Id));
            await db.SaveChangesAsync();
        }
        await LoadDatesAsync();
    }
}
