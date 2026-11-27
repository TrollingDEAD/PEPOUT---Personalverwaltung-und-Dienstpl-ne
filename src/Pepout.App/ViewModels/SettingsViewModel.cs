using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pepout.App.Services;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

/// <summary>Ein Wochentag in den Betriebsregeln.</summary>
public partial class DayRule(SettingsViewModel host, string name) : ObservableObject
{
    public string Name { get; } = name;
    public string Short { get; } = name[..2];

    [ObservableProperty] private bool _salesDay;
    [ObservableProperty] private double _minStaff;

    partial void OnSalesDayChanged(bool value) => host.MarkDirty();
    partial void OnMinStaffChanged(double value) => host.MarkDirty();
}

/// <summary>Eine Schichtvorlage; das Kürzel (z. B. "1") wird im Plan statt der Uhrzeit getippt.</summary>
public partial class ShiftRow : ObservableObject
{
    public int Id { get; set; }
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _code = "";
    [ObservableProperty] private string _start = "09:00";
    [ObservableProperty] private string _end = "17:30";
    [ObservableProperty] private double _breakMinutes = 30;
    [ObservableProperty] private string _classText = "";
    [ObservableProperty] private Brush _classBrush = Palette.Mid;
}

public class BranchItem(Branch branch, int persons, bool current)
{
    public Branch Branch { get; } = branch;
    public int Id => Branch.Id;
    public string Name => Branch.Name;
    public bool IsCurrent { get; } = current;
    public string Sub => $"{persons} {(persons == 1 ? "Person" : "Personen")}";
}

public record BackupItem(string Name, string Info);

public record AccentSwatch(string Hex, Brush Brush, bool IsSelected);

/// <summary>Einstellungen in fünf Bereichen: Betrieb, Regeln, Schichtvorlagen, Filialen, Daten &amp; Update.</summary>
public partial class SettingsViewModel(BranchContext branch, IDbContextFactory<PepoutDbContext> dbFactory, UiSettings ui, UpdateService updates)
    : ObservableObject, IPage
{
    private static readonly string[] DayNames = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];
    private bool _loading;
    private readonly List<int> _deletedShifts = [];

    public const string RepoUrl = UpdateService.RepoUrl;

    /// <summary>Halbstunden von 05:00 bis 23:30 – die Felder bleiben trotzdem frei editierbar (z. B. 09:15).</summary>
    public static IReadOnlyList<string> TimeOptions { get; } =
        [.. Enumerable.Range(10, 38).Select(i => TimeSpan.FromMinutes(i * 30).ToString("hh\\:mm"))];

    public IReadOnlyDictionary<string, string> States { get; } = HolidayCalendar.States;

    [ObservableProperty] private int _tab;                  // 0 Betrieb, 1 Regeln, 2 Schichten, 3 Filialen, 4 Daten & Update
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isDirty;

    // ---- Betrieb
    [ObservableProperty] private string _openFrom = "";
    [ObservableProperty] private string _openTo = "";
    [ObservableProperty] private string _state = "SN";
    public ObservableCollection<DayRule> Days { get; } = [];
    public ObservableCollection<string> HolidayChips { get; } = [];

    // ---- Regeln
    [ObservableProperty] private string _earlyBefore = "";
    [ObservableProperty] private string _lateFrom = "";
    [ObservableProperty] private double _maxVacation;
    [ObservableProperty] private double _weekDiff;
    [ObservableProperty] private double _accountWarn;
    [ObservableProperty] private double _accountAlert;
    [ObservableProperty] private double _minFreeSundays;
    [ObservableProperty] private string _cashSkill = "";
    [ObservableProperty] private string _closeSkill = "";
    public ObservableCollection<string> SkillNames { get; } = [];

    // ---- Schichten
    public ObservableCollection<ShiftRow> Shifts { get; } = [];

    // ---- Filialen
    public ObservableCollection<BranchItem> BranchItems { get; } = [];
    [ObservableProperty] private BranchItem? _selectedBranch;
    [ObservableProperty] private string _branchName = "";
    public string CurrentBranchName => branch.Current.Name;

    // ---- Daten & Update
    public string DataPath => DataPaths.AppData;
    public string Version => updates.IsInstalled ? $"Version {updates.CurrentVersion}" : "Entwicklungsversion (nicht installiert)";
    public string RepoText => RepoUrl.Replace("https://", "");
    public ObservableCollection<BackupItem> Backups { get; } = [];
    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty] private bool _updateAvailable;
    [ObservableProperty] private int _themeIndex;
    public ObservableCollection<AccentSwatch> Accents { get; } = [];

    // Felder, deren Änderung als "ungespeichert" gilt
    private static readonly HashSet<string> ConfigProps =
    [
        nameof(OpenFrom), nameof(OpenTo), nameof(State), nameof(EarlyBefore), nameof(LateFrom), nameof(MaxVacation), nameof(WeekDiff),
        nameof(AccountWarn), nameof(AccountAlert), nameof(MinFreeSundays), nameof(CashSkill), nameof(CloseSkill),
    ];

    public void MarkDirty() { if (!_loading) IsDirty = true; }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName is null) return;
        if (ConfigProps.Contains(e.PropertyName)) IsDirty = true;
        if (e.PropertyName is nameof(State)) RefreshHolidays();
        if (e.PropertyName is nameof(EarlyBefore) or nameof(LateFrom)) RefreshShiftClasses();
    }

    partial void OnThemeIndexChanged(int value)
    {
        if (_loading) return;
        ui.IsDark = value == 0;
        ThemeService.Apply(ui);
        ui.Save();
    }

    public async Task OnShownAsync()
    {
        await LoadAsync();
    }

    public async Task LoadAsync()
    {
        _loading = true;
        var c = branch.Config;
        OpenFrom = c.OpenFrom.ToString("HH\\:mm");
        OpenTo = c.OpenTo.ToString("HH\\:mm");
        State = c.State;
        EarlyBefore = c.EarlyBefore.ToString("HH\\:mm");
        LateFrom = c.LateFrom.ToString("HH\\:mm");
        MaxVacation = c.MaxVacationParallel;
        WeekDiff = c.WeekDiffWarn;
        AccountWarn = c.AccountWarn;
        AccountAlert = c.AccountAlert;
        MinFreeSundays = c.MinFreeSundays;
        CashSkill = c.CashSkill;
        CloseSkill = c.CloseSkill;

        Days.Clear();
        for (var i = 0; i < 7; i++)
            Days.Add(new DayRule(this, DayNames[i]) { SalesDay = c.SalesDays[i], MinStaff = c.MinStaff[i] });
        RefreshHolidays();

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            SkillNames.Clear();
            SkillNames.Add("");
            foreach (var s in await db.Skills.AsNoTracking().Where(s => s.BranchId == branch.Id).OrderBy(s => s.SortOrder).Select(s => s.Name).ToListAsync())
                SkillNames.Add(s);

            Shifts.Clear();
            _deletedShifts.Clear();
            foreach (var t in await db.ShiftTypes.AsNoTracking().Where(t => t.BranchId == branch.Id).OrderBy(t => t.Code).ToListAsync())
                Shifts.Add(new ShiftRow { Id = t.Id, Name = t.Name, Code = t.Code, Start = t.Start.ToString("HH\\:mm"), End = t.End.ToString("HH\\:mm"), BreakMinutes = t.BreakMinutes });
        }
        RefreshShiftClasses();

        await LoadBranchesAsync();
        LoadBackups();
        ThemeIndex = ui.IsDark ? 0 : 1;
        Accents.Clear();
        foreach (var hex in ThemeService.AccentPresets)
            Accents.Add(new AccentSwatch(hex, (Brush)new BrushConverter().ConvertFromString(hex)!, hex.Equals(ui.Accent, StringComparison.OrdinalIgnoreCase)));
        OnPropertyChanged(nameof(CurrentBranchName));
        OnPropertyChanged(nameof(Version));

        IsDirty = false;
        _loading = false;
    }

    private void RefreshHolidays()
    {
        HolidayChips.Clear();
        var year = DateTime.Today.Year;
        foreach (var (date, name) in HolidayCalendar.For(year, State).OrderBy(kv => kv.Key))
            HolidayChips.Add($"{date:dd.MM.}  {name}");
    }

    private void RefreshShiftClasses()
    {
        if (!TimeOnly.TryParse(EarlyBefore, out var early) || !TimeOnly.TryParse(LateFrom, out var late)) return;
        var cfg = new BranchConfig { EarlyBefore = early, LateFrom = late };
        foreach (var row in Shifts)
        {
            if (!TimeOnly.TryParse(row.Start, out var s) || !TimeOnly.TryParse(row.End, out var e) || s == e) { row.ClassText = ""; continue; }
            var cls = ShiftClassifier.Classify(new ShiftEntry(AssignmentKind.Work, s, e, 0), cfg);
            row.ClassText = cls switch { ShiftClass.Early => "Früh", ShiftClass.Late => "Spät", _ => "Mittel" };
            row.ClassBrush = cls switch { ShiftClass.Early => Palette.Early, ShiftClass.Late => Palette.Late, _ => Palette.Mid };
        }
    }

    // ================================================================== Betrieb und Regeln speichern

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!TimeOnly.TryParse(OpenFrom, out var of) || !TimeOnly.TryParse(OpenTo, out var ot) ||
            !TimeOnly.TryParse(EarlyBefore, out var eb) || !TimeOnly.TryParse(LateFrom, out var lf))
        { Message = "Uhrzeiten bitte als HH:mm eingeben, z. B. 09:30."; return; }
        if (ot <= of) { Message = "Die Öffnung muss vor dem Ladenschluss liegen."; return; }
        if (AccountAlert < AccountWarn) { Message = "Der Konto-Alarm darf nicht unter der Warnung liegen."; return; }

        await branch.SaveConfigAsync(new BranchConfig
        {
            OpenFrom = of, OpenTo = ot, EarlyBefore = eb, LateFrom = lf, State = State,
            MaxVacationParallel = (int)Math.Max(0, MaxVacation), WeekDiffWarn = Math.Max(0, WeekDiff),
            AccountWarn = Math.Max(0, AccountWarn), AccountAlert = Math.Max(0, AccountAlert), MinFreeSundays = (int)Math.Max(0, MinFreeSundays),
            CashSkill = CashSkill.Trim(), CloseSkill = CloseSkill.Trim(),
            SalesDays = [.. Days.Select(d => d.SalesDay)],
            MinStaff = [.. Days.Select(d => (int)Math.Max(0, d.MinStaff))],
        });
        IsDirty = false;
        Message = "Gespeichert – gilt sofort für Plan, Wochen-Check, Tagesansicht und Urlaub.";
    }

    [RelayCommand]
    private async Task DiscardAsync()
    {
        await LoadAsync();
        Message = "Änderungen verworfen.";
    }

    // ================================================================== Schichtvorlagen

    [RelayCommand]
    private void AddShift()
    {
        var next = Shifts.Count == 0 ? 1 : Shifts.Select(s => int.TryParse(s.Code, out var n) ? n : 0).Max() + 1;
        Shifts.Add(new ShiftRow { Name = "Neue Schicht", Code = next.ToString(), Start = "09:30", End = "18:00", BreakMinutes = 30 });
        RefreshShiftClasses();
    }

    [RelayCommand]
    private void DeleteShift(ShiftRow? row)
    {
        if (row is null) return;
        if (row.Id != 0) _deletedShifts.Add(row.Id);
        Shifts.Remove(row);
    }

    [RelayCommand]
    private async Task SaveShiftsAsync()
    {
        foreach (var s in Shifts)
        {
            if (!TimeOnly.TryParse(s.Start, out var st) || !TimeOnly.TryParse(s.End, out var en) || st == en)
            { Message = $"Schicht „{s.Name}“: Beginn und Ende bitte als HH:mm angeben (nicht gleich)."; return; }
            if (string.IsNullOrWhiteSpace(s.Code)) { Message = $"Schicht „{s.Name}“ braucht ein Kürzel – das tippst du im Plan statt der Uhrzeit."; return; }
        }
        if (Shifts.Select(s => s.Code.Trim().ToLowerInvariant()).Distinct().Count() != Shifts.Count)
        { Message = "Kürzel müssen eindeutig sein."; return; }

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            foreach (var id in _deletedShifts)
                db.ShiftTypes.RemoveRange(db.ShiftTypes.Where(t => t.Id == id && t.BranchId == branch.Id));
            foreach (var s in Shifts)
            {
                var t = s.Id == 0 ? new ShiftType { BranchId = branch.Id } : await db.ShiftTypes.FirstAsync(x => x.Id == s.Id);
                if (s.Id == 0) db.ShiftTypes.Add(t);
                t.Name = s.Name.Trim(); t.Code = s.Code.Trim();
                t.Start = TimeOnly.Parse(s.Start); t.End = TimeOnly.Parse(s.End); t.BreakMinutes = (int)Math.Max(0, s.BreakMinutes);
            }
            await db.SaveChangesAsync();
        }
        Message = "Schichtvorlagen gespeichert.";
        await LoadAsync();
    }

    // ================================================================== Filialen

    private async Task LoadBranchesAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var counts = await db.Employees.AsNoTracking().GroupBy(e => e.BranchId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var keep = SelectedBranch?.Id;
        BranchItems.Clear();
        foreach (var b in branch.Branches) BranchItems.Add(new BranchItem(b, counts.GetValueOrDefault(b.Id), b.Id == branch.Id));
        SelectedBranch = BranchItems.FirstOrDefault(b => b.Id == keep) ?? BranchItems.FirstOrDefault(b => b.IsCurrent);
    }

    [RelayCommand]
    private async Task AddBranchAsync()
    {
        if (string.IsNullOrWhiteSpace(BranchName)) { Message = "Bitte einen Namen für die neue Filiale eingeben."; return; }
        await branch.CreateAsync(BranchName);
        BranchName = "";
        await LoadBranchesAsync();
        Message = "Filiale angelegt – oben links kannst du zu ihr wechseln. Sie startet mit neutralen Abteilungen und Regeln.";
    }

    [RelayCommand]
    private async Task RenameBranchAsync()
    {
        if (SelectedBranch is null || string.IsNullOrWhiteSpace(BranchName)) { Message = "Filiale wählen und neuen Namen eingeben."; return; }
        await branch.RenameAsync(SelectedBranch.Id, BranchName);
        BranchName = "";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteBranchAsync()
    {
        if (SelectedBranch is null) return;
        if (branch.Branches.Count <= 1) { Message = "Die letzte Filiale kann nicht gelöscht werden."; return; }
        var ask = MessageBox.Show($"Filiale „{SelectedBranch.Name}“ mit allen Mitarbeitern und Plänen endgültig löschen?",
            "Filiale löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;
        await branch.DeleteAsync(SelectedBranch.Id);
        await LoadAsync();
    }

    // ================================================================== Daten, Update, Darstellung

    private void LoadBackups()
    {
        Backups.Clear();
        if (!Directory.Exists(DataPaths.Backups)) return;
        foreach (var f in new DirectoryInfo(DataPaths.Backups).GetFiles("*.db").OrderByDescending(f => f.LastWriteTime).Take(12))
            Backups.Add(new BackupItem(f.Name, $"{f.LastWriteTime:dd.MM.yyyy HH:mm} · {f.Length / 1024.0:0} KB"));
    }

    [RelayCommand]
    private void CreateBackup()
    {
        try
        {
            Directory.CreateDirectory(DataPaths.Backups);
            var target = Path.Combine(DataPaths.Backups, $"manuell-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            using (var src = new SqliteConnection($"Data Source={DataPaths.Database};Pooling=False"))
            using (var dst = new SqliteConnection($"Data Source={target};Pooling=False"))
            {
                src.Open(); dst.Open();
                src.BackupDatabase(dst);   // konsistente Kopie, auch während die App läuft
            }
            LoadBackups();
            Message = $"Sicherung erstellt: {Path.GetFileName(target)}";
        }
        catch (Exception ex) { Message = "Sicherung fehlgeschlagen: " + ex.Message; }
    }

    [RelayCommand] private void OpenDataFolder() => Open(DataPaths.AppData);
    [RelayCommand] private void OpenBackupFolder() { Directory.CreateDirectory(DataPaths.Backups); Open(DataPaths.Backups); }
    [RelayCommand] private void OpenLogFolder() { Directory.CreateDirectory(DataPaths.Logs); Open(DataPaths.Logs); }
    [RelayCommand] private void OpenRepo() => Open(RepoUrl);

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch { /* kein Standardprogramm – nichts zu tun */ }
    }

    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        if (!updates.IsInstalled) { UpdateStatus = "Dies ist eine Entwicklungsversion – Updates gibt es nur bei einer installierten Version."; return; }
        UpdateStatus = "Suche nach Updates …";
        var v = await updates.CheckAsync();
        UpdateAvailable = v is not null;
        UpdateStatus = v is null ? "Du hast die neueste Version." : $"Version {v} ist verfügbar.";
    }

    [RelayCommand] private Task InstallUpdateAsync() => updates.DownloadAndRestartAsync();

    [RelayCommand]
    private void SetAccent(string? hex)
    {
        if (hex is null) return;
        ui.Accent = hex;
        ThemeService.Apply(ui);
        ui.Save();
        for (var i = 0; i < Accents.Count; i++)
            Accents[i] = Accents[i] with { IsSelected = Accents[i].Hex.Equals(hex, StringComparison.OrdinalIgnoreCase) };
    }
}
