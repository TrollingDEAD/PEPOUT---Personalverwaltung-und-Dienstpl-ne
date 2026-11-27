using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class MinStaffEntry(string day) : ObservableObject
{
    public string Day { get; } = day;
    [ObservableProperty] private int _value;
    [ObservableProperty] private bool _salesDay;
}

/// <summary>Regeln der aktuellen Filiale und Verwaltung der Filialen.</summary>
public partial class SettingsViewModel(BranchContext branch) : ObservableObject, IPage
{
    private static readonly string[] DayNames = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];

    [ObservableProperty] private string _openFrom = "";
    [ObservableProperty] private string _openTo = "";
    [ObservableProperty] private string _earlyBefore = "";
    [ObservableProperty] private string _lateFrom = "";
    [ObservableProperty] private int _maxVacation;
    [ObservableProperty] private string _weekDiff = "";
    [ObservableProperty] private string _state = "SN";
    [ObservableProperty] private string _cashSkill = "";
    [ObservableProperty] private string _closeSkill = "";
    [ObservableProperty] private string _accountWarn = "";
    [ObservableProperty] private string _accountAlert = "";
    [ObservableProperty] private int _minFreeSundays;
    [ObservableProperty] private string _message = "";

    [ObservableProperty] private Branch? _selectedBranch;
    [ObservableProperty] private string _branchName = "";

    public IReadOnlyDictionary<string, string> States { get; } = Pepout.Core.Planning.HolidayCalendar.States;
    public ObservableCollection<MinStaffEntry> MinStaff { get; } = [.. DayNames.Select(d => new MinStaffEntry(d))];
    public ObservableCollection<Branch> Branches { get; } = [];
    public string CurrentBranchName => branch.Current.Name;

    public Task OnShownAsync()
    {
        Load();
        return Task.CompletedTask;
    }

    public void Load()
    {
        var c = branch.Config;
        OpenFrom = c.OpenFrom.ToString("HH\\:mm");
        OpenTo = c.OpenTo.ToString("HH\\:mm");
        EarlyBefore = c.EarlyBefore.ToString("HH\\:mm");
        LateFrom = c.LateFrom.ToString("HH\\:mm");
        MaxVacation = c.MaxVacationParallel;
        WeekDiff = c.WeekDiffWarn.ToString("0.##");
        State = c.State;
        CashSkill = c.CashSkill;
        CloseSkill = c.CloseSkill;
        AccountWarn = c.AccountWarn.ToString("0.##");
        AccountAlert = c.AccountAlert.ToString("0.##");
        MinFreeSundays = c.MinFreeSundays;
        for (var i = 0; i < 7; i++) { MinStaff[i].Value = c.MinStaff[i]; MinStaff[i].SalesDay = c.SalesDays[i]; }
        Message = "";
        OnPropertyChanged(nameof(CurrentBranchName));
        LoadBranches();
    }

    private void LoadBranches()
    {
        Branches.Clear();
        foreach (var b in branch.Branches) Branches.Add(b);
        SelectedBranch = Branches.FirstOrDefault(b => b.Id == branch.Id);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!TimeOnly.TryParse(OpenFrom, out var of) || !TimeOnly.TryParse(OpenTo, out var ot) ||
            !TimeOnly.TryParse(EarlyBefore, out var eb) || !TimeOnly.TryParse(LateFrom, out var lf))
        {
            Message = "Uhrzeiten bitte als HH:mm eingeben, z. B. 09:30.";
            return;
        }
        if (ot <= of) { Message = "Die Öffnung muss vor dem Ladenschluss liegen."; return; }
        if (!double.TryParse(WeekDiff.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var diff) || diff < 0)
        {
            Message = "Die Soll-Abweichung muss eine Zahl ≥ 0 sein.";
            return;
        }

        if (!TryNumber(AccountWarn, out var warn) || !TryNumber(AccountAlert, out var alert) || alert < warn)
        {
            Message = "Konto-Schwellen: Warnung und Alarm als Zahlen eingeben, Alarm nicht kleiner als Warnung.";
            return;
        }

        await branch.SaveConfigAsync(new BranchConfig
        {
            State = State, CashSkill = CashSkill.Trim(), CloseSkill = CloseSkill.Trim(),
            AccountWarn = warn, AccountAlert = alert, MinFreeSundays = Math.Max(0, MinFreeSundays),
            SalesDays = [.. MinStaff.Select(m => m.SalesDay)],
            OpenFrom = of, OpenTo = ot, EarlyBefore = eb, LateFrom = lf,
            MaxVacationParallel = Math.Max(0, MaxVacation),
            MinStaff = [.. MinStaff.Select(m => Math.Max(0, m.Value))],
            WeekDiffWarn = diff,
        });
        Message = "Gespeichert – gilt sofort für den Wochen-Check.";
    }

    private static bool TryNumber(string s, out double value) =>
        double.TryParse(s.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 0;

    [RelayCommand]
    private async Task AddBranchAsync()
    {
        if (string.IsNullOrWhiteSpace(BranchName)) { Message = "Bitte einen Namen für die neue Filiale eingeben."; return; }
        await branch.CreateAsync(BranchName);
        BranchName = "";
        LoadBranches();
        Message = "Filiale angelegt. Oben links kannst du zu ihr wechseln.";
    }

    [RelayCommand]
    private async Task RenameBranchAsync()
    {
        if (SelectedBranch is null || string.IsNullOrWhiteSpace(BranchName)) { Message = "Filiale wählen und neuen Namen eingeben."; return; }
        await branch.RenameAsync(SelectedBranch.Id, BranchName);
        BranchName = "";
        Load();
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
        Load();
    }
}
