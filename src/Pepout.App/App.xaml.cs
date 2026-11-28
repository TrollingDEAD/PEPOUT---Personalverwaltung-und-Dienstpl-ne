using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pepout.App.Services;
using Pepout.App.ViewModels;
using Pepout.Data;
using Serilog;

namespace Pepout.App;

public partial class App : Application
{
    private IHost? _host;
    private SharedSession? _session;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Services.Accessibility.Install();
        Directory.CreateDirectory(DataPaths.AppData);

        BackupDatabase();
        var legacy = DbInitializer.BackupLegacyDatabase();

        _host = Host.CreateDefaultBuilder()
            .UseSerilog((_, cfg) => cfg.WriteTo.File(
                Path.Combine(DataPaths.Logs, "pepout-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14))
            .ConfigureServices(s =>
            {
                s.AddDbContextFactory<PepoutDbContext>(o => o.UseSqlite(DataPaths.ConnectionString).AddInterceptors(new DataVersionInterceptor(), new AuditInterceptor(() => CurrentUser.Name)));
                s.AddSingleton(UiSettings.Load());
                s.AddSingleton(StartOptions.Parse(e.Args));
                s.AddSingleton<BranchContext>();
                s.AddSingleton<WeekRepository>();
                s.AddSingleton<PlanImportService>();
                s.AddSingleton<ImportWorkflow>();
                s.AddSingleton<UpdateService>();
                s.AddSingleton<PrintService>();
                s.AddSingleton<DashboardViewModel>();
                s.AddSingleton<PlanViewModel>();
                s.AddSingleton<PostingViewModel>();
                s.AddSingleton<DayViewModel>();
                s.AddSingleton<PersonPlanViewModel>();
                s.AddSingleton<StandardWeeksViewModel>();
                s.AddSingleton<WishesViewModel>();
                s.AddSingleton<SkillsViewModel>();
                s.AddSingleton<RulesViewModel>();
                s.AddSingleton<VacationViewModel>();
                s.AddSingleton<SickViewModel>();
                s.AddSingleton<TimeTrackingViewModel>();
                s.AddSingleton<PayViewModel>();
                s.AddSingleton<ScenarioViewModel>();
                s.AddSingleton<AuditViewModel>();
                s.AddSingleton<SwapBoardViewModel>();
                s.AddSingleton<CommandPaletteService>();
                s.AddSingleton<NotificationService>();
                s.AddSingleton<EvaluationViewModel>();
                s.AddSingleton<EmployeesViewModel>();
                s.AddSingleton<SettingsViewModel>();
                s.AddSingleton<ShellViewModel>();
                s.AddSingleton<MainWindow>();
            })
            .Build();

        Accessibility.Register();
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Error(ex.Exception, "Unbehandelter Fehler");
            ex.Handled = true;
            var ask = MessageBox.Show(
                "Hier ist etwas schiefgelaufen:\n" + ex.Exception.Message + "\n\nDeine Daten sind sicher; PEPOUT läuft weiter. Soll ein Diagnose-Paket auf dem Desktop erstellt werden, damit sich der Fehler finden lässt?",
                "PEPOUT – Fehler", MessageBoxButton.YesNo, MessageBoxImage.Error);
            if (ask != MessageBoxResult.Yes) return;
            _ = CreateDiagnosticsAsync();
        };

        await _host.StartAsync();

        try
        {
            await DbInitializer.InitializeAsync(_host.Services.GetRequiredService<IDbContextFactory<PepoutDbContext>>());
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Datenbank konnte nicht gestartet werden");
            MessageBox.Show("Die Datenbank konnte nicht gestartet werden:\n" + ex.Message, "PEPOUT", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        // Anmeldung, sobald Benutzerkonten angelegt sind (Einstellungen › Benutzer)
        var auth = new AuthService(_host.Services.GetRequiredService<IDbContextFactory<PepoutDbContext>>());
        if (await auth.AnyActiveAsync())
        {
            ThemeService.Apply(_host.Services.GetRequiredService<UiSettings>());
            var user = LoginWindow.Prompt(auth);
            if (user is null) { Shutdown(); return; }
            CurrentUser.SignIn(user);
        }

        ThemeService.Apply(_host.Services.GetRequiredService<UiSettings>());
        ThemeService.Watch(_host.Services.GetRequiredService<UiSettings>());
        var mainWindow = _host.Services.GetRequiredService<MainWindow>();
        if (DataPaths.IsCustomFolder && Environment.GetEnvironmentVariable("PEPOUT_DATA") is not { Length: > 0 })
        {
            _session = new SharedSession(() => CurrentUser.Name);
            _host.Services.GetRequiredService<ShellViewModel>().AttachSession(_session);
        }
        mainWindow.Show();

        // Erster Start ohne Daten: Willkommen
        var ui = _host.Services.GetRequiredService<UiSettings>();
        if (!ui.WelcomeShown)
        {
            var branchCtx = _host.Services.GetRequiredService<BranchContext>();
            await branchCtx.LoadAsync(ui.LastBranchId);
            var weeksRepo = _host.Services.GetRequiredService<WeekRepository>();
            if ((await weeksRepo.LoadEmployeesAsync(branchCtx.Id, onlyActive: false)).Count == 0 && CurrentUser.IsManager)
            {
                switch (WelcomeWindow.Prompt())
                {
                    case WelcomeChoice.Demo:
                        await DemoData.SeedAsync(_host.Services.GetRequiredService<IDbContextFactory<PepoutDbContext>>(), branchCtx.Id, DateOnly.FromDateTime(DateTime.Today));
                        await _host.Services.GetRequiredService<ShellViewModel>().ReloadDataCommand.ExecuteAsync(null);
                        break;
                    case WelcomeChoice.Import:
                        await _host.Services.GetRequiredService<ImportWorkflow>().RunAsync();
                        break;
                }
            }
            ui.WelcomeShown = true;
            ui.Save();
        }

        // Nach einem Update: kurz zeigen, was neu ist
        var updates = _host.Services.GetRequiredService<UpdateService>();
        if (updates.IsInstalled && WhatsNew.ForVersion(updates.CurrentVersion, ui) is { } news)
            MessageBox.Show(mainWindow, news, $"Neu in PEPOUT {updates.CurrentVersion}", MessageBoxButton.OK, MessageBoxImage.Information);

        // Schnelle Integritätsprüfung im Hintergrund; bei Fehlern sofort Hinweis auf die Sicherungen
        _ = Task.Run(async () =>
        {
            try
            {
                var health = await DbHealth.CheckAsync();
                if (!health.Ok)
                    await Dispatcher.InvokeAsync(() => MessageBox.Show(
                        $"{health.Message}\n\nBitte unter Einstellungen › Daten & Update eine Sicherung wiederherstellen und das Diagnose-Paket erstellen.",
                        "PEPOUT – Datenbank prüfen", MessageBoxButton.OK, MessageBoxImage.Warning));
            }
            catch (Exception ex) { Log.Warning(ex, "Integritätsprüfung fehlgeschlagen"); }
        });

        if (legacy is not null)
            MessageBox.Show($"Die Datenbank einer frühen Testversion wurde nicht übernommen, sondern gesichert:\n{legacy}\n\n" +
                            "PEPOUT beginnt mit einer frischen Datenbank. Deine Pläne kannst du über „Plan importieren“ erneut einlesen.",
                "PEPOUT", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Tägliche Kopie der Datenbank (die letzten 14 bleiben erhalten).</summary>
    private async Task CreateDiagnosticsAsync()
    {
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var file = await DiagnosticsPackage.CreateAsync(Directory.Exists(desktop) ? desktop : DataPaths.LocalFolder,
                _host!.Services.GetRequiredService<IDbContextFactory<PepoutDbContext>>(), _host.Services.GetRequiredService<UpdateService>().CurrentVersion);
            DiagnosticsPackage.Reveal(file);
        }
        catch (Exception ex) { Log.Warning(ex, "Diagnose-Paket fehlgeschlagen"); }
    }

    private static void BackupDatabase()
    {
        try
        {
            if (!File.Exists(DataPaths.Database)) return;
            Directory.CreateDirectory(DataPaths.Backups);
            var target = Path.Combine(DataPaths.Backups, $"pepout-{DateTime.Today:yyyy-MM-dd}.db");
            if (!File.Exists(target)) File.Copy(DataPaths.Database, target);
            foreach (var old in Directory.GetFiles(DataPaths.Backups, "pepout-*.db").OrderDescending().Skip(14))
                File.Delete(old);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Backup fehlgeschlagen");
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _session?.Dispose();
        if (_host is not null) { await _host.StopAsync(); _host.Dispose(); }
        base.OnExit(e);
    }
}
