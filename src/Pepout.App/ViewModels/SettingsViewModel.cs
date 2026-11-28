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

public partial class UserRow(SettingsViewModel host, AppUser user, bool isCurrent) : ObservableObject
{
    public int Id { get; } = user.Id;
    public string Name { get; } = user.Name;
    public bool IsCurrent { get; } = isCurrent;
    [ObservableProperty] private int _roleIndex = (int)user.Role;
    [ObservableProperty] private bool _isActive = user.IsActive;
    public string Status => IsActive ? "aktiv" : "gesperrt";

    partial void OnRoleIndexChanged(int value) => host.UserChanged(this);
    partial void OnIsActiveChanged(bool value) { OnPropertyChanged(nameof(Status)); host.UserChanged(this); }
}

/// <summary>Ein Tag mit abweichender Öffnung in den Einstellungen.</summary>
public partial class OverrideRow(SettingsViewModel host) : ObservableObject
{
    [ObservableProperty] private DateTime _date = DateTime.Today.AddDays(1);
    /// <summary>0 = geschlossen, 1 = andere Öffnung.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOpenSpecial))] private int _mode;
    [ObservableProperty] private string _fromText = "";
    [ObservableProperty] private string _toText = "";
    [ObservableProperty] private double _minStaff;
    [ObservableProperty] private string _note = "";
    public bool IsOpenSpecial => Mode == 1;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        host.MarkDirty();
    }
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

public record BackupItem(string Name, string Info, string Path);

public record AccentSwatch(string Hex, Brush Brush, bool IsSelected);

/// <summary>Einstellungen in vier Bereichen: Betrieb, Schichten, Filialen, Daten &amp; Update. Prüfregeln stehen unter „Regeln“.</summary>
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

    [ObservableProperty] private int _tab;                  // 0 Betrieb, 1 Schichten, 2 Filialen, 3 Daten & Update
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
    public ObservableCollection<OverrideRow> Overrides { get; } = [];
    public ObservableCollection<UserRow> Users { get; } = [];
    private bool _loadingUsers;
    public bool AuthActive => Users.Any(u => u.IsActive);
    public bool NoUsers => Users.Count == 0;
    public string CurrentUserText => CurrentUser.AuthEnabled ? $"Angemeldet als {CurrentUser.Name} ({CurrentUser.RoleText(CurrentUser.Role)})" : "Keine Anmeldung aktiv – jeder, der die App öffnet, hat Leitungsrechte.";

    private AuthService Auth => new(dbFactory);

    private async Task LoadUsersAsync()
    {
        _loadingUsers = true;
        await using var db = await dbFactory.CreateDbContextAsync();
        Users.Clear();
        foreach (var u in await db.Users.AsNoTracking().OrderBy(u => u.Name).ToListAsync())
            Users.Add(new UserRow(this, u, CurrentUser.AuthEnabled && u.Name == CurrentUser.Name));
        _loadingUsers = false;
        OnPropertyChanged(nameof(AuthActive));
        OnPropertyChanged(nameof(NoUsers));
        OnPropertyChanged(nameof(CurrentUserText));
    }

    /// <summary>Rolle oder Sperre eines Kontos wurde geändert.</summary>
    public async void UserChanged(UserRow row)
    {
        if (_loadingUsers) return;
        var role = (UserRole)row.RoleIndex;
        if (await Auth.WouldLockOutAsync(row.Id, !row.IsActive, role))
        {
            Message = "Es muss mindestens ein aktives Konto mit Leitungsrechten bleiben.";
            await LoadUsersAsync();
            return;
        }
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var u = await db.Users.FirstAsync(x => x.Id == row.Id);
            u.Role = role;
            u.IsActive = row.IsActive;
            await db.SaveChangesAsync();
        }
        Message = $"Konto „{row.Name}“ aktualisiert.";
        OnPropertyChanged(nameof(AuthActive));
    }

    [RelayCommand]
    private async Task AddUserAsync()
    {
        var name = PromptWindow.AskText("Neues Konto", "Benutzername:", "", "z. B. Maria");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (Users.Any(u => u.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))) { Message = "Diesen Benutzernamen gibt es schon."; return; }
        var pw = PromptWindow.AskPassword("Passwort", $"Passwort für „{name.Trim()}“ (mindestens 6 Zeichen):");
        if (pw is null) return;
        if (pw.Length < 6) { Message = "Das Passwort ist zu kurz (mindestens 6 Zeichen)."; return; }
        var again = PromptWindow.AskPassword("Passwort wiederholen", "Zur Sicherheit noch einmal eingeben:");
        if (again != pw) { Message = "Die Passwörter stimmen nicht überein."; return; }

        var first = Users.Count == 0;
        var user = await Auth.CreateAsync(name, pw, first ? UserRole.Manager : UserRole.Planner);
        if (first) CurrentUser.SignIn(user);   // wer die Anmeldung einrichtet, bleibt angemeldet
        Message = first ? "Anmeldung eingerichtet. Ab dem nächsten Start fragt PEPOUT nach Benutzername und Passwort." : $"Konto „{user.Name}“ angelegt (Rolle Planen).";
        await LoadUsersAsync();
    }

    [RelayCommand]
    private async Task ResetPasswordAsync(UserRow? row)
    {
        if (row is null) return;
        var pw = PromptWindow.AskPassword("Neues Passwort", $"Neues Passwort für „{row.Name}“ (mindestens 6 Zeichen):");
        if (pw is null) return;
        if (pw.Length < 6) { Message = "Das Passwort ist zu kurz (mindestens 6 Zeichen)."; return; }
        await Auth.SetPasswordAsync(row.Id, pw);
        Message = $"Passwort von „{row.Name}“ geändert.";
    }

    [RelayCommand]
    private async Task RemoveAuthAsync()
    {
        var ask = Dialogs.Show("Anmeldung ausschalten und alle Konten löschen?\n\nDanach kann jeder, der die App öffnet, alles ansehen und ändern.", "Anmeldung",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            db.Users.RemoveRange(db.Users);
            await db.SaveChangesAsync();
        }
        CurrentUser.SignOut();
        Message = "Anmeldung ausgeschaltet.";
        await LoadUsersAsync();
    }

    public ObservableCollection<BackupItem> BackupsPlaceholder { get; } = [];
    [ObservableProperty] private bool _closedOnHolidays = true;
    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty] private bool _updateAvailable;
    [ObservableProperty] private int _themeIndex;
    public ObservableCollection<AccentSwatch> Accents { get; } = [];

    // Felder, deren Änderung als "ungespeichert" gilt
    private static readonly HashSet<string> ConfigProps =
    [
        nameof(OpenFrom), nameof(OpenTo), nameof(State), nameof(EarlyBefore), nameof(LateFrom), nameof(ClosedOnHolidays),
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
        ClosedOnHolidays = c.ClosedOnHolidays;
        Overrides.Clear();
        foreach (var o in c.DayOverrides.OrderBy(o => o.Date))
            Overrides.Add(new OverrideRow(this)
            {
                Date = o.Date.ToDateTime(TimeOnly.MinValue), Mode = o.Closed ? 0 : 1, Note = o.Note,
                FromText = o.From?.ToString("HH\\:mm") ?? "", ToText = o.To?.ToString("HH\\:mm") ?? "", MinStaff = o.MinStaff ?? 0,
            });

        Days.Clear();
        for (var i = 0; i < 7; i++)
            Days.Add(new DayRule(this, DayNames[i]) { SalesDay = c.SalesDays[i], MinStaff = c.MinStaff[i] });
        RefreshHolidays();

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            Shifts.Clear();
            _deletedShifts.Clear();
            foreach (var t in await db.ShiftTypes.AsNoTracking().Where(t => t.BranchId == branch.Id).OrderBy(t => t.Code).ToListAsync())
                Shifts.Add(new ShiftRow { Id = t.Id, Name = t.Name, Code = t.Code, Start = t.Start.ToString("HH\\:mm"), End = t.End.ToString("HH\\:mm"), BreakMinutes = t.BreakMinutes });
        }
        RefreshShiftClasses();

        await LoadBranchesAsync();
        LoadBackups();
        await LoadUsersAsync();
        await RefreshDemoAsync();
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

        // Auf einer Kopie der aktuellen Regeln arbeiten, damit eigene Regeln, Personenregeln und Prüf-Einstellungen erhalten bleiben.
        var cfg = BranchConfig.FromJson(branch.Config.ToJson());
        cfg.OpenFrom = of; cfg.OpenTo = ot; cfg.EarlyBefore = eb; cfg.LateFrom = lf; cfg.State = State;
        cfg.SalesDays = [.. Days.Select(d => d.SalesDay)];
        cfg.ClosedOnHolidays = ClosedOnHolidays;
        var overrides = new List<DayOverride>();
        foreach (var o in Overrides)
        {
            TimeOnly? from = null, to = null;
            if (o.Mode == 1)
            {
                if (o.FromText.Trim().Length > 0) { if (!TimeOnly.TryParse(o.FromText, out var f)) { Message = $"{o.Date:dd.MM.yyyy}: Beginn bitte als HH:mm angeben."; return; } from = f; }
                if (o.ToText.Trim().Length > 0) { if (!TimeOnly.TryParse(o.ToText, out var t)) { Message = $"{o.Date:dd.MM.yyyy}: Ende bitte als HH:mm angeben."; return; } to = t; }
                if ((from ?? of) >= (to ?? ot)) { Message = $"{o.Date:dd.MM.yyyy}: Der Beginn muss vor dem Ende liegen."; return; }
            }
            overrides.Add(new DayOverride
            {
                Date = DateOnly.FromDateTime(o.Date), Closed = o.Mode == 0, From = from, To = to, Note = o.Note.Trim(),
                MinStaff = o.Mode == 1 && o.MinStaff > 0 ? (int)o.MinStaff : null,
            });
        }
        if (overrides.GroupBy(o => o.Date).Any(g => g.Count() > 1)) { Message = "Ein Datum ist mehrfach unter „Abweichende Tage“ eingetragen."; return; }
        cfg.DayOverrides = [.. overrides.OrderBy(o => o.Date)];
        cfg.MinStaff = [.. Days.Select(d => (int)Math.Max(0, d.MinStaff))];
        await branch.SaveConfigAsync(cfg);
        IsDirty = false;
        Message = "Gespeichert – gilt sofort für Plan, Wochen-Check, Tagesansicht und Urlaub.";
    }

    [RelayCommand]
    private void AddOverride()
    {
        Overrides.Add(new OverrideRow(this));
        MarkDirty();
    }

    [RelayCommand]
    private void RemoveOverride(OverrideRow? row)
    {
        if (row is null) return;
        Overrides.Remove(row);
        MarkDirty();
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
        var ask = Dialogs.Show($"Filiale „{SelectedBranch.Name}“ mit allen Mitarbeitern und Plänen endgültig löschen?",
            "Filiale löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;
        var safety = SafetyBackup.Create("filiale-loeschen");
        await branch.DeleteAsync(SelectedBranch.Id);
        await LoadAsync();
        if (safety is not null) Message = $"Filiale gelöscht. Sicherung davor: {Path.GetFileName(safety)}";
    }

    // ================================================================== Daten, Update, Darstellung

    private void LoadBackups()
    {
        Backups.Clear();
        if (!Directory.Exists(DataPaths.Backups)) return;
        foreach (var f in new DirectoryInfo(DataPaths.Backups).GetFiles("*.db").OrderByDescending(f => f.LastWriteTime).Take(12))
            Backups.Add(new BackupItem(f.Name, $"{f.LastWriteTime:dd.MM.yyyy HH:mm} · {f.Length / 1024.0:0} KB", f.FullName));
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

    /// <summary>Spielt eine Sicherung zurück. Der aktuelle Stand wird vorher gesichert, danach startet PEPOUT neu.</summary>
    [RelayCommand]
    private void RestoreBackup(BackupItem? item)
    {
        if (item is null || !File.Exists(item.Path)) return;
        var ask = Dialogs.Show(
            $"Sicherung „{item.Name}“ ({item.Info}) wiederherstellen?\n\nAlle Änderungen seit dieser Sicherung gehen verloren. Der aktuelle Stand wird vorher als „vor-wiederherstellung“ gesichert. PEPOUT startet danach neu.",
            "Sicherung wiederherstellen", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;
        try
        {
            Directory.CreateDirectory(DataPaths.Backups);
            var safety = Path.Combine(DataPaths.Backups, $"vor-wiederherstellung-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            using (var src = new SqliteConnection($"Data Source={DataPaths.Database};Pooling=False"))
            using (var dst = new SqliteConnection($"Data Source={safety};Pooling=False"))
            {
                src.Open(); dst.Open();
                src.BackupDatabase(dst);
            }

            SqliteConnection.ClearAllPools();
            foreach (var ext in new[] { "-wal", "-shm" })
                if (File.Exists(DataPaths.Database + ext)) File.Delete(DataPaths.Database + ext);
            File.Copy(item.Path, DataPaths.Database, overwrite: true);
            DataVersion.Bump();

            if (Environment.ProcessPath is { } exe) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            Application.Current.Shutdown();
        }
        catch (Exception ex) { Message = "Wiederherstellen fehlgeschlagen: " + ex.Message; }
    }

    public bool IsSharedFolder => DataPaths.IsCustomFolder;
    public string FolderModeText => DataPaths.IsCustomFolder
        ? "Die Daten liegen in einem gemeinsamen Ordner. Mehrere Rechner können PEPOUT darauf öffnen; PEPOUT zeigt, wer sonst noch geöffnet hat, und meldet Änderungen anderer Rechner."
        : "Die Daten liegen lokal auf diesem Rechner. Für gemeinsames Planen auf mehreren Rechnern kannst du einen Ordner auf einem Netzlaufwerk wählen.";

    private static void RestartApp()
    {
        if (Environment.ProcessPath is { } exe) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        Application.Current.Shutdown();
    }

    /// <summary>Verlegt die Daten in einen anderen Ordner, z. B. auf ein Netzlaufwerk für mehrere Rechner.</summary>
    [RelayCommand]
    private void ChangeDataFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Datenordner wählen (z. B. ein Ordner auf dem Netzlaufwerk)" };
        if (dlg.ShowDialog() != true) return;
        var target = dlg.FolderName;
        if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(DataPaths.AppData), StringComparison.OrdinalIgnoreCase)) { Message = "Das ist schon der aktuelle Datenordner."; return; }

        var targetDb = Path.Combine(target, "pepout.db");
        var exists = File.Exists(targetDb);
        var ask = Dialogs.Show(exists
                ? $"Im Ordner\n{target}\nliegt schon eine PEPOUT-Datenbank. Diese verwenden?\n\nDie jetzige Datenbank bleibt unverändert im alten Ordner. PEPOUT startet danach neu."
                : $"Die jetzige Datenbank wird nach\n{target}\nkopiert und danach dort verwendet. PEPOUT startet neu.\n\nAlle Rechner, die gemeinsam planen, wählen denselben Ordner.",
            "Datenordner wechseln", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes) return;
        try
        {
            if (!exists)
            {
                Directory.CreateDirectory(target);
                using var src = new SqliteConnection($"Data Source={DataPaths.Database};Pooling=False");
                using var dst = new SqliteConnection($"Data Source={targetDb};Pooling=False");
                src.Open(); dst.Open();
                src.BackupDatabase(dst);
            }
            DataPaths.SetFolder(target);
            RestartApp();
        }
        catch (Exception ex) { Message = "Datenordner wechseln fehlgeschlagen: " + ex.Message; }
    }

    [RelayCommand]
    private void ResetDataFolder()
    {
        if (!DataPaths.IsCustomFolder) return;
        var ask = Dialogs.Show($"Zurück zum lokalen Datenordner\n{DataPaths.LocalFolder}?\n\nDort liegt der letzte lokale Stand, nicht der des gemeinsamen Ordners. Vorher am besten eine Sicherung kopieren.",
            "Datenordner", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;
        DataPaths.SetFolder(null);
        RestartApp();
    }

    /// <summary>Windows-Meldungen für Fristen, offene Anträge und Lücken (pro Rechner).</summary>
    public bool NotificationsEnabled
    {
        get => ui.Notifications;
        set { ui.Notifications = value; ui.Save(); OnPropertyChanged(); }
    }

    // ---- Beispieldaten
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoDemo))] private bool _hasDemo;
    public bool NoDemo => !HasDemo;

    private async Task RefreshDemoAsync() => HasDemo = await DemoData.HasDemoAsync(dbFactory, branch.Id);

    [RelayCommand]
    private async Task LoadDemoAsync()
    {
        if (await DemoData.HasDemoAsync(dbFactory, branch.Id)) { Message = "Die Beispieldaten sind schon geladen."; return; }
        await DemoData.SeedAsync(dbFactory, branch.Id, DateOnly.FromDateTime(DateTime.Today));
        DataVersion.Bump();
        await RefreshDemoAsync();
        Message = "Beispieldaten geladen: zwölf erfundene Personen mit Standardwochen und zwei geplanten Wochen.";
    }

    [RelayCommand]
    private async Task RemoveDemoAsync()
    {
        var ask = Dialogs.Show("Alle Beispielpersonen mit ihren Plänen entfernen? Deine eigenen Daten bleiben unberührt.", "Beispieldaten entfernen", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes) return;
        var n = await DemoData.RemoveAsync(dbFactory, branch.Id);
        DataVersion.Bump();
        await RefreshDemoAsync();
        Message = $"{n} Beispielpersonen entfernt.";
    }

    // ---- Datenbank-Gesundheit und Diagnose
    [ObservableProperty] private string _healthText = "";
    [ObservableProperty] private string _updateNotes = "";
    public bool HasUpdateNotes => UpdateNotes.Length > 0;
    partial void OnUpdateNotesChanged(string value) => OnPropertyChanged(nameof(HasUpdateNotes));

    [RelayCommand]
    private async Task CheckHealthAsync()
    {
        HealthText = "Prüfe …";
        var r = await DbHealth.CheckAsync(full: true);
        HealthText = $"{r.Message} Größe {r.SizeBytes / 1024.0 / 1024:0.0} MB, davon {r.ReclaimableBytes / 1024.0 / 1024:0.0} MB ungenutzt. " +
                     (r.FreeDiskBytes < 0 ? "" : $"Frei auf dem Laufwerk: {r.FreeDiskBytes / 1024.0 / 1024 / 1024:0.0} GB.") +
                     (r.FreeDiskBytes is >= 0 and < 500L * 1024 * 1024 ? " Achtung: wenig freier Speicher!" : "");
    }

    [RelayCommand]
    private async Task VacuumAsync()
    {
        if (DataPaths.IsCustomFolder)
        {
            var ask = Dialogs.Show("Die Datenbank liegt in einem gemeinsamen Ordner. Das Verkleinern funktioniert nur, wenn kein anderer Rechner PEPOUT geöffnet hat.\n\nJetzt verkleinern?", "Datenbank verkleinern", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes) return;
        }
        try
        {
            CreateBackup();   // Sicherheitskopie vorher
            await DbHealth.VacuumAsync();
            await CheckHealthAsync();
            Message = "Datenbank verkleinert (Sicherung vorher erstellt).";
        }
        catch (Exception ex) { Message = "Verkleinern fehlgeschlagen: " + ex.Message; }
    }

    [RelayCommand]
    private async Task CreateDiagnosticsAsync()
    {
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var file = await DiagnosticsPackage.CreateAsync(Directory.Exists(desktop) ? desktop : DataPaths.LocalFolder, dbFactory, Version);
            Message = $"Diagnose-Paket erstellt: {file}";
            DiagnosticsPackage.Reveal(file);
        }
        catch (Exception ex) { Message = "Diagnose-Paket fehlgeschlagen: " + ex.Message; }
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
        UpdateNotes = v is null ? "" : updates.PendingNotes;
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
