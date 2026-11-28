using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

/// <summary>Eine eingebaute Prüfung mit Schalter und Schwere.</summary>
public partial class CheckSettingItem(string key, string title, string description, string defaultText) : ObservableObject
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    public string Description { get; } = description;
    public string DefaultText { get; } = defaultText;
    [ObservableProperty] private bool _enabled = true;
    /// <summary>0 = Standard, 1 = Warnung, 2 = Fehler.</summary>
    [ObservableProperty] private int _mode;

    // Welche Einstellung direkt an dieser Prüfung angezeigt wird
    public bool ShowCash => Key == "cash";
    public bool ShowClose => Key == "close";
    public bool ShowVacation => Key == "vacation";
    public bool ShowTarget => Key == "target";
    public bool ShowConsecutive => Key == "consecutive";
    public bool ShowStaffingHint => Key == "staffing";
}

public partial class DayFlag(string label, bool on = false) : ObservableObject
{
    public string Label { get; } = label;
    [ObservableProperty] private bool _isOn = on;
}

public partial class CustomRuleItem : ObservableObject
{
    public static readonly string[] DayNames = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];

    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [ObservableProperty] private string _name = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSkillType))] private int _typeIndex;
    [ObservableProperty] private bool _enabled = true;
    /// <summary>0 = Warnung, 1 = Fehler.</summary>
    [ObservableProperty] private int _severityIndex;
    [ObservableProperty] private string _fromText = "09:30";
    [ObservableProperty] private string _toText = "20:00";
    [ObservableProperty] private string _skill = "";
    [ObservableProperty] private double _count = 1;
    public DayFlag[] Days { get; set; } = DayNames.Select((n, i) => new DayFlag(n, i < 6)).ToArray();
    public bool IsSkillType => TypeIndex == 0;
}

public partial class PersonRuleItem(Employee employee, string summary) : ObservableObject
{
    public Employee Employee { get; } = employee;
    public string Name => Employee.DisplayName;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRule), nameof(NoRule))] private string _summary = summary;
    public bool HasRule => Summary.Length > 0;
    public bool NoRule => Summary.Length == 0;
}

/// <summary>Regeln: eingebaute Prüfungen einstellen, eigene Regeln anlegen und verbindliche Regeln je Person festlegen.</summary>
public partial class RulesViewModel(BranchContext branch, WeekRepository weeks, IDbContextFactory<PepoutDbContext> dbFactory) : ObservableObject, IPage
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    [ObservableProperty] private int _tab;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private double _maxConsecutive = 6;
    [ObservableProperty] private double _maxVacation;
    [ObservableProperty] private double _weekDiff;
    [ObservableProperty] private double _accountWarn;
    [ObservableProperty] private double _accountAlert;
    [ObservableProperty] private double _minFreeSundays;
    [ObservableProperty] private string _cashSkill = "";
    [ObservableProperty] private string _closeSkill = "";
    /// <summary>Fähigkeiten zur Auswahl, mit leerem Eintrag für "nicht prüfen".</summary>
    public ObservableCollection<string> SkillChoices { get; } = [];

    public ObservableCollection<CheckSettingItem> Checks { get; } = [];
    public ObservableCollection<CustomRuleItem> Rules { get; } = [];
    public ObservableCollection<PersonRuleItem> People { get; } = [];
    public ObservableCollection<string> SkillNames { get; } = [];
    public ObservableCollection<StatChip> Stats { get; } = [];

    // Editor der gewählten Person
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPerson))] private PersonRuleItem? _selectedPerson;
    public bool HasPerson => SelectedPerson is not null;
    public DayFlag[] PersonDays { get; private set; } = CustomRuleItem.DayNames.Select(n => new DayFlag(n)).ToArray();
    [ObservableProperty] private bool _noEarly;
    [ObservableProperty] private bool _noLate;
    [ObservableProperty] private double _pMaxConsecutive;
    [ObservableProperty] private double _pMaxDaysPerWeek;
    [ObservableProperty] private double _pMaxHoursPerDay;
    [ObservableProperty] private double _pMinWeekHours;
    [ObservableProperty] private double _pMaxWeekHours;
    [ObservableProperty] private string _pNote = "";

    public event Action? PersonLoaded;

    private static readonly (string Key, string Title, string Description, string Default)[] BuiltIn =
    [
        ("staffing", "Besetzung unter Minimum", "Zu wenige Verkaufskräfte je Halbstunde. Die Mindestbesetzung je Wochentag stellst du in den Einstellungen ein.", "Fehler"),
        ("cash", "Kasse unbesetzt", "Zu einer Zeit ist niemand mit der Fähigkeit Kasse im Haus.", "Fehler"),
        ("close", "Kassenabschluss fehlt", "Am Tag ist bei Ladenschluss niemand mit der Fähigkeit Abschluss da.", "Warnung"),
        ("skills", "Fähigkeit unter Minimum", "Eine Fähigkeit mit Mindestanzahl ist an einem Tag zu selten vertreten.", "Warnung"),
        ("breaks", "Pausen zu knapp", "Weniger Pause als gesetzlich nötig (30 Min ab 6 h, 45 Min ab 9 h).", "Fehler"),
        ("law", "Arbeitszeitrecht", "Mehr als 10 Std Arbeitszeit, unter 11 Std Ruhezeit oder überlappende Schichten.", "Fehler"),
        ("vacation", "Urlaub über Limit", "Mehr Personen gleichzeitig im Urlaub als erlaubt.", "Warnung"),
        ("target", "Soll-Abweichung", "Wochenstunden weichen stark vom Vertrag ab.", "Warnung"),
        ("empty", "Ohne Eintrag", "Person hat in der ganzen Woche keinen Eintrag.", "Warnung"),
        ("wishes", "Wünsche verletzt", "Ein Dienst liegt auf einem Wunsch-frei- oder Nicht-verfügbar-Tag.", "Warnung / Fehler"),
        ("consecutive", "Zu viele Tage am Stück", "Mehr Arbeitstage hintereinander als erlaubt, auch über den Wochenwechsel.", "Warnung"),
        ("holiday", "Arbeit an Feiertagen", "Jemand ist an einem gesetzlichen Feiertag eingeplant.", "Warnung"),
        ("trainee", "Azubi allein im Laden", "Zu einer Zeit steht ein Azubi ohne ausgebildete Verkaufskraft im Laden.", "Warnung"),
        ("sequence", "Spät gefolgt von Früh", "Jemand hat nach einem Spätdienst am nächsten Tag Frühdienst (auch wenn die Ruhezeit reicht).", "Warnung"),
        ("expiry", "Qualifikation abgelaufen", "Eine befristete Qualifikation ist abgelaufen oder läuft diese Woche ab. Abgelaufene zählen in den Prüfungen nicht mehr.", "Warnung"),
        ("person", "Personenregeln verletzt", "Verbindliche Regeln einer Person (siehe Reiter Personen).", "Fehler"),
    ];

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var cfg = branch.Config;
        MaxConsecutive = cfg.MaxConsecutiveDays;
        MaxVacation = cfg.MaxVacationParallel;
        WeekDiff = cfg.WeekDiffWarn;
        AccountWarn = cfg.AccountWarn;
        AccountAlert = cfg.AccountAlert;
        MinFreeSundays = cfg.MinFreeSundays;
        CashSkill = cfg.CashSkill;
        CloseSkill = cfg.CloseSkill;

        Checks.Clear();
        foreach (var (key, title, desc, def) in BuiltIn)
        {
            var item = new CheckSettingItem(key, title, desc, def);
            if (cfg.CheckSettings.TryGetValue(key, out var s))
            {
                item.Enabled = s.Enabled;
                item.Mode = s.Strict switch { false => 1, true => 2, _ => 0 };
            }
            Checks.Add(item);
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        SkillNames.Clear();
        SkillChoices.Clear();
        SkillChoices.Add("");
        foreach (var s in await db.Skills.AsNoTracking().Where(s => s.BranchId == branch.Id).OrderBy(s => s.SortOrder).Select(s => s.Name).ToListAsync())
        { SkillNames.Add(s); SkillChoices.Add(s); }

        Rules.Clear();
        foreach (var r in cfg.CustomRules)
            Rules.Add(new CustomRuleItem
            {
                Id = r.Id, Name = r.Name, TypeIndex = r.Type == CustomRuleType.MinSkill ? 0 : 1, Enabled = r.Enabled, SeverityIndex = r.Strict ? 1 : 0,
                FromText = r.From.ToString("HH\\:mm"), ToText = r.To.ToString("HH\\:mm"), Skill = r.Skill, Count = r.Count,
                Days = CustomRuleItem.DayNames.Select((n, i) => new DayFlag(n, i < r.Days.Length && r.Days[i])).ToArray(),
            });

        var keep = SelectedPerson?.Employee.Id;
        People.Clear();
        foreach (var e in await weeks.LoadEmployeesAsync(branch.Id))
            People.Add(new PersonRuleItem(e, cfg.RuleFor(e.Id)?.Summary ?? ""));
        SelectedPerson = People.FirstOrDefault(p => p.Employee.Id == keep) ?? People.FirstOrDefault();

        var active = Checks.Count(c => c.Enabled);
        Stats.Clear();
        Stats.Add(new StatChip("Prüfungen aktiv", $"{active} von {Checks.Count}", active == Checks.Count ? Palette.Ok : Palette.Warn));
        Stats.Add(new StatChip("Eigene Regeln", Rules.Count(r => r.Enabled).ToString(), Palette.Mid));
        Stats.Add(new StatChip("Personen mit Regeln", People.Count(p => p.HasRule).ToString(), Palette.Mid));
    }

    partial void OnSelectedPersonChanged(PersonRuleItem? value)
    {
        var r = value is null ? null : branch.Config.RuleFor(value.Employee.Id);
        PersonDays = CustomRuleItem.DayNames.Select((n, i) => new DayFlag(n, r is not null && i < r.FreeDays.Length && r.FreeDays[i])).ToArray();
        OnPropertyChanged(nameof(PersonDays));
        NoEarly = r?.NoEarly ?? false;
        NoLate = r?.NoLate ?? false;
        PMaxConsecutive = r?.MaxConsecutiveDays ?? 0;
        PMaxDaysPerWeek = r?.MaxDaysPerWeek ?? 0;
        PMaxHoursPerDay = r?.MaxHoursPerDay ?? 0;
        PMinWeekHours = r?.MinWeekHours ?? 0;
        PMaxWeekHours = r?.MaxWeekHours ?? 0;
        PNote = r?.Note ?? "";
        PersonLoaded?.Invoke();
    }

    private static bool TryTime(string s, out TimeOnly t)
    {
        s = (s ?? "").Trim().Replace('.', ':');
        if (s.Length > 0 && !s.Contains(':')) s = s.Length <= 2 ? s + ":00" : s.Insert(s.Length - 2, ":");
        return TimeOnly.TryParseExact(s, ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t);
    }

    private static BranchConfig Clone(BranchConfig c) => BranchConfig.FromJson(c.ToJson());

    /// <summary>Speichert die Einstellungen der Prüfungen und die eigenen Regeln.</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        var cfg = Clone(branch.Config);
        if (AccountAlert < AccountWarn) { Message = "Der Konto-Alarm darf nicht unter der Warnung liegen."; return; }
        cfg.MaxConsecutiveDays = (int)Math.Max(0, MaxConsecutive);
        cfg.MaxVacationParallel = (int)Math.Max(0, MaxVacation);
        cfg.WeekDiffWarn = Math.Max(0, WeekDiff);
        cfg.AccountWarn = Math.Max(0, AccountWarn);
        cfg.AccountAlert = Math.Max(0, AccountAlert);
        cfg.MinFreeSundays = (int)Math.Max(0, MinFreeSundays);
        cfg.CashSkill = (CashSkill ?? "").Trim();
        cfg.CloseSkill = (CloseSkill ?? "").Trim();

        cfg.CheckSettings.Clear();
        foreach (var c in Checks)
            if (!c.Enabled || c.Mode != 0)
                cfg.CheckSettings[c.Key] = new CheckSetting { Enabled = c.Enabled, Strict = c.Mode switch { 1 => false, 2 => true, _ => null } };

        var rules = new List<CustomRule>();
        var n = 0;
        foreach (var r in Rules)
        {
            n++;
            if (string.IsNullOrWhiteSpace(r.Name)) { Message = $"Regel {n}: bitte einen Namen vergeben."; return; }
            if (!TryTime(r.FromText, out var from) || !TryTime(r.ToText, out var to) || to <= from)
            { Message = $"Regel „{r.Name}“: Zeitfenster nicht lesbar oder Ende vor Beginn (Beispiel 10:00 bis 18:00)."; return; }
            if (r.IsSkillType && string.IsNullOrWhiteSpace(r.Skill)) { Message = $"Regel „{r.Name}“: bitte eine Fähigkeit wählen."; return; }
            if (!r.Days.Any(d => d.IsOn)) { Message = $"Regel „{r.Name}“: mindestens ein Wochentag nötig."; return; }
            rules.Add(new CustomRule
            {
                Id = r.Id, Name = r.Name.Trim(), Type = r.IsSkillType ? CustomRuleType.MinSkill : CustomRuleType.MinStaff, Enabled = r.Enabled,
                Strict = r.SeverityIndex == 1, From = from, To = to, Skill = r.IsSkillType ? r.Skill : "", Count = (int)Math.Max(1, r.Count),
                Days = r.Days.Select(d => d.IsOn).ToArray(),
            });
        }
        cfg.CustomRules = rules;

        await branch.SaveConfigAsync(cfg);
        Message = "Gespeichert – der Wochen-Check nutzt die Regeln sofort.";
        await LoadAsync();
    }

    [RelayCommand]
    private void AddRule(string type)
    {
        var skillType = type == "skill";
        Rules.Add(new CustomRuleItem
        {
            Name = skillType ? "Mindestens eine Person mit Fähigkeit" : "Mindestbesetzung im Zeitfenster",
            TypeIndex = skillType ? 0 : 1, Skill = skillType ? SkillNames.FirstOrDefault() ?? "" : "", FromText = "10:00", ToText = "18:00", Count = skillType ? 1 : 2,
            Days = CustomRuleItem.DayNames.Select((d, i) => new DayFlag(d, i == 5)).ToArray(),
        });
        Message = "Neue Regel unten angelegt – anpassen und speichern.";
    }

    [RelayCommand]
    private void DeleteRule(CustomRuleItem? rule)
    {
        if (rule is null) return;
        Rules.Remove(rule);
        Message = "Regel entfernt – mit „Speichern“ übernehmen.";
    }

    /// <summary>Speichert die Regeln der gewählten Person. Ohne jede Einstellung wird die Regel entfernt.</summary>
    [RelayCommand]
    private async Task SavePersonAsync()
    {
        if (SelectedPerson is null) return;
        if (PMinWeekHours > 0 && PMaxWeekHours > 0 && PMinWeekHours > PMaxWeekHours) { Message = "Mindest-Stunden liegen über dem Höchstwert."; return; }

        var cfg = Clone(branch.Config);
        var id = SelectedPerson.Employee.Id;
        cfg.PersonRules.RemoveAll(r => r.EmployeeId == id);
        var rule = new PersonRule
        {
            EmployeeId = id, FreeDays = PersonDays.Select(d => d.IsOn).ToArray(), NoEarly = NoEarly, NoLate = NoLate,
            MaxConsecutiveDays = (int)Math.Max(0, PMaxConsecutive), MaxDaysPerWeek = (int)Math.Max(0, PMaxDaysPerWeek),
            MaxHoursPerDay = Math.Max(0, PMaxHoursPerDay), MinWeekHours = Math.Max(0, PMinWeekHours), MaxWeekHours = Math.Max(0, PMaxWeekHours), Note = PNote.Trim(),
        };
        if (!rule.IsEmpty || rule.Note.Length > 0) cfg.PersonRules.Add(rule);

        await branch.SaveConfigAsync(cfg);
        Message = rule.IsEmpty ? $"Keine Regeln mehr für {SelectedPerson.Name}." : $"Regeln für {SelectedPerson.Name} gespeichert.";
        await LoadAsync();
    }

    [RelayCommand]
    private void ClearPerson()
    {
        foreach (var d in PersonDays) d.IsOn = false;
        NoEarly = NoLate = false;
        PMaxConsecutive = PMaxDaysPerWeek = PMaxHoursPerDay = PMinWeekHours = PMaxWeekHours = 0;
        PNote = "";
    }
}
