using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pepout.App.Services;
using Pepout.App.ViewModels;
using Pepout.Core.Models;
using Pepout.Data;

namespace Pepout.App.Tests;

/// <summary>Sammelt WPF-Bindungsfehler, die sonst nur im Ausgabefenster auftauchen.</summary>
public sealed class BindingErrorListener : TraceListener
{
    public List<string> Errors { get; } = [];
    public override void Write(string? message) { }
    public override void WriteLine(string? message)
    {
        if (message is not null && (message.Contains("BindingExpression path error") || message.Contains("Cannot find") || message.Contains("not found")))
            lock (Errors) Errors.Add(message);
    }
}

/// <summary>
/// Startet die echte App-Umgebung (Styles, Datenbank, ViewModels) in einem eigenen STA-Thread mit frischer Wegwerf-Datenbank.
/// Tests laufen über <see cref="RunAsync"/> auf diesem Thread.
/// </summary>
public sealed class AppFixture : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private Exception? _startupError;

    public Dispatcher Dispatcher { get; private set; } = null!;
    public IServiceProvider Services { get; private set; } = null!;
    public BindingErrorListener Bindings { get; } = new();

    public AppFixture()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "WPF-Test" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(60));
        if (_startupError is not null) throw new InvalidOperationException("Start der Test-Umgebung fehlgeschlagen", _startupError);
    }

    private void Run()
    {
        try
        {
            Dispatcher = Dispatcher.CurrentDispatcher;
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();

            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(Bindings);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;

            Dialogs.Show = (_, _, _, _) => MessageBoxResult.Yes;   // Rückfragen automatisch bestätigen
            Dialogs.AskText = (_, _, initial, _) => string.IsNullOrEmpty(initial) ? "Test-Aushang" : initial;

            var s = new ServiceCollection();
            s.AddLogging();
            s.AddDbContextFactory<PepoutDbContext>(o => o.UseSqlite(DataPaths.ConnectionString).AddInterceptors(new DataVersionInterceptor(), new AuditInterceptor(() => CurrentUser.Name)));
            s.AddSingleton(UiSettings.Load());
            s.AddSingleton(StartOptions.Parse([]));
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
            Services = s.BuildServiceProvider();

            var factory = Services.GetRequiredService<IDbContextFactory<PepoutDbContext>>();
            DbInitializer.InitializeAsync(factory).GetAwaiter().GetResult();
            Seed(factory).GetAwaiter().GetResult();
            Services.GetRequiredService<BranchContext>().LoadAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex) { _startupError = ex; }
        finally { _ready.Set(); }

        if (_startupError is null) Dispatcher.Run();
    }

    public static readonly DateOnly TestMonday = new(2026, 3, 2);   // ein Montag, in Sachsen ohne Feiertag in der Woche

    /// <summary>Sechs Verkaufskräfte mit Kasse/Abschluss bei zwei von ihnen.</summary>
    private static async Task Seed(IDbContextFactory<PepoutDbContext> factory)
    {
        await using var db = await factory.CreateDbContextAsync();
        var branch = await db.Branches.FirstAsync();
        var sales = await db.Departments.FirstAsync(d => d.CountsAsSales && d.Name == "Verkauf");
        var skills = await db.Skills.Where(s => s.BranchId == branch.Id).ToListAsync();
        var names = new[] { "Anders", "Berger", "Clemens", "Dorn", "Ehlert", "Fuchs" };
        for (var i = 0; i < names.Length; i++)
        {
            var e = new Employee { BranchId = branch.Id, Salutation = "Frau", LastName = names[i], FirstName = "Test", DepartmentId = sales.Id, SortOrder = i, WeeklyHours = 40, VacationDays = 30 };
            db.Employees.Add(e);
            await db.SaveChangesAsync();
            if (i < 3) foreach (var s in skills) db.EmployeeSkills.Add(new EmployeeSkill { EmployeeId = e.Id, SkillId = s.Id });
        }
        await db.SaveChangesAsync();
    }

    public Task<T> RunAsync<T>(Func<Task<T>> work) => Dispatcher.InvokeAsync(work).Task.Unwrap();
    public Task RunAsync(Func<Task> work) => Dispatcher.InvokeAsync(work).Task.Unwrap();

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    public async Task<List<Employee>> EmployeesAsync()
    {
        var factory = Get<IDbContextFactory<PepoutDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        return await db.Employees.AsNoTracking().Include(e => e.Department).OrderBy(e => e.SortOrder).ToListAsync();
    }

    public async Task<List<ShiftAssignment>> AssignmentsAsync(DateOnly from, DateOnly to)
    {
        var factory = Get<IDbContextFactory<PepoutDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        return await db.Assignments.AsNoTracking().Where(a => a.Date >= from && a.Date <= to).ToListAsync();
    }

    public async Task ClearPlanAsync()
    {
        var factory = Get<IDbContextFactory<PepoutDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        db.Assignments.RemoveRange(db.Assignments);
        db.TimeBookings.RemoveRange(db.TimeBookings);
        await db.SaveChangesAsync();
    }

    /// <summary>Wartet, bis eine Bedingung erfüllt ist (die App speichert Zellbearbeitungen im Hintergrund).</summary>
    public static async Task EventuallyAsync(Func<Task<bool>> condition, int seconds = 10)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (await condition()) return;
            await Task.Delay(50);
        }
        Assert.Fail("Bedingung wurde nicht rechtzeitig erfüllt.");
    }

    public void Dispose()
    {
        try { Dispatcher.InvokeShutdown(); } catch { /* beim Beenden egal */ }
        try { Directory.Delete(TestEnvironment.DataDir, recursive: true); } catch { /* Datei evtl. noch gesperrt */ }
    }
}

[CollectionDefinition("App")]
public class AppCollection : ICollectionFixture<AppFixture>;
