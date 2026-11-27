using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pepout.App.Services;

namespace Pepout.App.ViewModels;

public partial class MainViewModel(EmployeesViewModel employees, PlanViewModel plan, UpdateService updates) : ObservableObject
{
    public EmployeesViewModel Employees { get; } = employees;
    public PlanViewModel Plan { get; } = plan;

    [ObservableProperty] private string? _availableUpdate;

    public string Version => updates.CurrentVersion;

    [RelayCommand]
    public async Task StartAsync()
    {
        await Employees.LoadAsync();
        AvailableUpdate = await updates.CheckAsync();
    }

    [RelayCommand]
    private Task InstallUpdateAsync() => updates.DownloadAndRestartAsync();
}
