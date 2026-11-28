using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pepout.App.Services;
using Pepout.Core.Models;
using Pepout.Data;
using Wpf.Ui.Controls;

namespace Pepout.App.ViewModels;

public class NavItem(string key, string group, string title, SymbolRegular symbol, IPage page)
{
    public string Key { get; } = key;
    public string Group { get; } = group;
    public string Title { get; } = title;
    public SymbolRegular Symbol { get; } = symbol;
    public IPage Page { get; } = page;
}

public class PostingViewModel(PlanViewModel plan, PrintService printer) : IPage
{
    public PlanViewModel Plan { get; } = plan;
    public PrintService Printer { get; } = printer;
    public Task OnShownAsync() => Plan.LoadAsync();
}

/// <summary>Hauptfenster: Navigation nach Arbeitsschritten, Filialwahl, Status und Updates.</summary>
public partial class ShellViewModel : ObservableObject
{
    private readonly BranchContext _branch;
    private readonly UiSettings _ui;
    private readonly StartOptions _start;
    private readonly DayViewModel _day;
    private readonly EvaluationViewModel _evaluation;
    private readonly VacationViewModel _vacation;
    private readonly EmployeesViewModel _employeesVm;
    private readonly SettingsViewModel _settings;
    private readonly UpdateService _updates;
    private readonly SkillsViewModel _skills;
    private readonly RulesViewModel _rules;
    private readonly PersonPlanViewModel _person;
    private bool _syncing;

    public ShellViewModel(BranchContext branch, UiSettings ui, StartOptions start, UpdateService updates, ImportWorkflow import,
        DashboardViewModel dashboard, PlanViewModel plan, DayViewModel day, PersonPlanViewModel person, StandardWeeksViewModel standard, WishesViewModel wishes,
        SkillsViewModel skills, RulesViewModel rules, VacationViewModel vacation, SickViewModel sick, TimeTrackingViewModel time, PayViewModel pay, ScenarioViewModel scenario, AuditViewModel audit, SwapBoardViewModel swaps, EvaluationViewModel evaluation, PostingViewModel posting,
        EmployeesViewModel employees, SettingsViewModel settings)
    {
        _branch = branch;
        _start = start;
        _day = day;
        _evaluation = evaluation;
        _vacation = vacation;
        _employeesVm = employees;
        _settings = settings;
        _skills = skills;
        _rules = rules;
        _person = person;
        _ui = ui;
        _updates = updates;
        Plan = plan;

        NavItem[] all =
        [
            new("dashboard", "START", "Cockpit", SymbolRegular.Home24, dashboard),
            new("plan", "PLANEN", "Wochenplan", SymbolRegular.CalendarLtr24, plan),
            new("day", "PLANEN", "Tagesansicht", SymbolRegular.CalendarClock24, day),
            new("person", "PLANEN", "Einzelplan", SymbolRegular.Person24, person),
            new("swaps", "PLANEN", "Tauschbörse", SymbolRegular.ArrowSwap24, swaps),
            new("standard", "PLANEN", "Standardwochen", SymbolRegular.CalendarTemplate24, standard),
            new("wishes", "PLANEN", "Wünsche", SymbolRegular.HeartPulse24, wishes),
            new("skills", "PRÜFEN", "Fähigkeiten", SymbolRegular.Certificate24, skills),
            new("rules", "PRÜFEN", "Regeln", SymbolRegular.ShieldCheckmark24, rules),
            new("scenario", "PRÜFEN", "Szenario", SymbolRegular.BranchFork24, scenario),
            new("vacation", "ABWESENHEIT", "Urlaub", SymbolRegular.WeatherSunny24, vacation),
            new("sick", "ABWESENHEIT", "Krankenstand", SymbolRegular.Stethoscope24, sick),
            new("time", "AUSWERTEN", "Zeiterfassung", SymbolRegular.Timer24, time),
            new("pay", "AUSWERTEN", "Abrechnung", SymbolRegular.Money24, pay),
            new("evaluation", "AUSWERTEN", "Auswertung", SymbolRegular.DataBarVertical24, evaluation),
            new("posting", "AUSHÄNGEN", "Aushang", SymbolRegular.Print24, posting),
            new("employees", "VERWALTEN", "Mitarbeiter", SymbolRegular.People24, employees),
            new("audit", "VERWALTEN", "Protokoll", SymbolRegular.ClipboardTaskListLtr24, audit),
            new("settings", "VERWALTEN", "Einstellungen", SymbolRegular.Settings24, settings),
        ];
        Items = [.. all.Where(i => CurrentUser.CanOpen(i.Key))];

        dashboard.NavigateRequested += Navigate;
        _dashboard = dashboard;
        employees.ShowInPlanRequested += name => { plan.Filter = name; Navigate("plan"); };
        person.OpenPlanRequested += () => Navigate("plan");
        day.OpenPlanRequested += date => { plan.Monday = Pepout.Core.Planning.WeekMath.MondayOf(date); Navigate("plan"); };
        import.Imported += monday =>
        {
            plan.Monday = monday;
            plan.Message = "Import abgeschlossen";
            Navigate("plan");
        };
        plan.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlanViewModel.Message)) Status = plan.Message;
        };
        branch.ListChanged += RefreshBranches;
        branch.Changed += () =>
        {
            _ui.LastBranchId = _branch.Id;
            _ui.Save();
            RefreshBranches();
            _ = Selected?.Page.OnShownAsync();
        };
    }

    public PlanViewModel Plan { get; }
    public IReadOnlyList<NavItem> Items { get; }
    public ObservableCollection<Branch> Branches { get; } = [];

    [ObservableProperty] private NavItem? _selected;
    [ObservableProperty] private object? _current;
    [ObservableProperty] private Branch? _selectedBranch;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string? _availableUpdate;

    public string Version => _updates.IsInstalled ? $"PEPOUT v{_updates.CurrentVersion}" : "PEPOUT · Entwicklungsversion";

    partial void OnSelectedChanged(NavItem? value)
    {
        if (value is null) return;
        Current = value.Page;
        _ = value.Page.OnShownAsync();
    }

    partial void OnSelectedBranchChanged(Branch? value)
    {
        if (_syncing || value is null || value.Id == _branch.Id) return;
        _ = _branch.SwitchAsync(value.Id);
    }

    // ---- Gemeinsamer Datenordner: Hinweise auf andere Rechner und Änderungen von außen
    private Pepout.Data.SharedSession? _session;
    private bool _externalChange;
    [ObservableProperty] private string _noticeText = "";
    [ObservableProperty] private bool _hasNotice;
    [ObservableProperty] private bool _showReload;

    public void AttachSession(Pepout.Data.SharedSession session)
    {
        _session = session;
        session.OthersChanged += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(UpdateNotice);
        session.ExternalChange += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { _externalChange = true; UpdateNotice(); });
    }

    private void UpdateNotice()
    {
        var parts = new List<string>();
        if (_externalChange) parts.Add("Die Daten wurden an einem anderen Rechner geändert.");
        if (_session is { Others.Count: > 0 } s)
            parts.Add("Zurzeit auch geöffnet: " + string.Join(", ", s.Others.Select(o => $"{o.User} ({o.Machine})")) + " – dieselbe Woche besser nicht gleichzeitig bearbeiten.");
        NoticeText = string.Join("  ", parts);
        HasNotice = parts.Count > 0;
        ShowReload = _externalChange;
    }

    [RelayCommand]
    private async Task ReloadDataAsync()
    {
        Pepout.Data.DataVersion.Bump();
        _session?.Acknowledge();
        _externalChange = false;
        UpdateNotice();
        await _branch.LoadAsync(_branch.Id);
        if (Current is IPage page) await page.OnShownAsync();
    }

    private System.Windows.Threading.DispatcherTimer? _refresh;
    private DashboardViewModel? _dashboard;

    /// <summary>Alle 30 Minuten das Cockpit neu berechnen, damit neue Hinweise als Windows-Meldung erscheinen, auch wenn die App im Hintergrund läuft.</summary>
    private void StartBackgroundCheck()
    {
        if (_refresh is not null || _dashboard is null) return;
        _refresh = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        _refresh.Tick += async (_, _) => { try { await _dashboard.LoadAsync(); } catch { /* beim nächsten Mal wieder */ } };
        _refresh.Start();
    }

    public void Navigate(string key) => Selected = Items.FirstOrDefault(i => i.Key == key) ?? Selected;

    private void RefreshBranches()
    {
        _syncing = true;
        Branches.Clear();
        foreach (var b in _branch.Branches) Branches.Add(b);
        SelectedBranch = Branches.FirstOrDefault(b => b.Id == _branch.Id);
        _syncing = false;
    }

    [RelayCommand]
    public async Task StartAsync()
    {
        await _branch.LoadAsync(_ui.LastBranchId);
        RefreshBranches();
        if (_start.Date is { } d) { Plan.Monday = Pepout.Core.Planning.WeekMath.MondayOf(d); _day.Day = d.ToDateTime(TimeOnly.MinValue); }
        if (_start.Tab is { } tab) { _evaluation.Tab = tab; _vacation.Tab = tab; _employeesVm.Tab = tab; _settings.Tab = tab; _skills.Tab = tab; _rules.Tab = tab; }
        if (_start.Mode is { } mode) { _vacation.ViewMode = mode; _person.Mode = mode; }
        if (_start.Date is { } sd) _vacation.Month = new DateOnly(sd.Year, sd.Month, 1);
        Selected = Items.FirstOrDefault(i => i.Key == _start.Page) ?? Items[0];
        StartBackgroundCheck();
        AvailableUpdate = await _updates.CheckAsync();
    }

    [RelayCommand]
    private Task InstallUpdateAsync() => _updates.DownloadAndRestartAsync();
}
