using System.Windows;
using System.Windows.Threading;
using Pepout.App.ViewModels;

namespace Pepout.App.Tests;

/// <summary>Öffnet jede Seite im echten Hauptfenster und prüft, dass sie ohne Ausnahme und ohne Bindungsfehler lädt.</summary>
[Collection("App")]
public class PageSmokeTests(AppFixture app)
{
    public static IEnumerable<object[]> Pages() =>
        new[] { "dashboard", "plan", "day", "person", "standard", "wishes", "skills", "rules", "vacation", "sick", "time", "pay", "scenario", "audit", "evaluation", "posting", "employees", "settings" }
            .Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Page_loads_without_errors(string key)
    {
        await app.RunAsync(async () =>
        {
            var window = app.Get<MainWindow>();
            if (!window.IsVisible)
            {
                window.WindowState = WindowState.Normal;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -20000;
                window.ShowActivated = false;
                window.Show();
            }

            var shell = app.Get<ShellViewModel>();
            lock (app.Bindings.Errors) app.Bindings.Errors.Clear();
            shell.Navigate(key);
            if (shell.Current is IPage page) await page.OnShownAsync();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            window.UpdateLayout();
        });

        string[] errors;
        lock (app.Bindings.Errors) errors = [.. app.Bindings.Errors];
        Assert.True(errors.Length == 0, $"Bindungsfehler auf „{key}“:\n" + string.Join("\n", errors.Take(5)));
    }

    /// <summary>Gegenprobe: der Fehlersammler schlägt bei einer absichtlich kaputten Bindung an, die Seitentests prüfen also etwas.</summary>
    [Fact]
    public async Task Binding_listener_detects_a_broken_binding()
    {
        await app.RunAsync(async () =>
        {
            lock (app.Bindings.Errors) app.Bindings.Errors.Clear();
            var text = new System.Windows.Controls.TextBlock { DataContext = new object() };
            text.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new System.Windows.Data.Binding("GibtEsNicht"));
            text.Measure(new Size(100, 20));
            await text.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        });

        lock (app.Bindings.Errors) Assert.NotEmpty(app.Bindings.Errors);
    }

    [Fact]
    public async Task Swap_and_replacement_windows_load_without_binding_errors()
    {
        await app.RunAsync(async () =>
        {
            lock (app.Bindings.Errors) app.Bindings.Errors.Clear();
            var date = new DateOnly(2026, 3, 2);
            var shift = new Pepout.Core.Planning.ShiftEntry(Pepout.Core.Models.AssignmentKind.Work, new TimeOnly(9, 30), new TimeOnly(18, 0), 30);
            var employees = await app.EmployeesAsync();

            var swap = new SwapWindow("Frau Test", date, shift, [new Pepout.Core.Planning.SwapOption(employees[0], shift, ["Beispiel"], Pepout.Core.Planning.CheckSeverity.Warning)], _ => Task.CompletedTask);
            swap.Measure(new Size(800, 600));
            var gap = new Pepout.Core.Planning.Gap(date, new TimeOnly(10, 0), new TimeOnly(14, 0), "Kasse");
            var replace = new ReplacementWindow(gap, [], _ => Task.CompletedTask);
            replace.Measure(new Size(800, 600));
            await swap.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        });

        string[] errors;
        lock (app.Bindings.Errors) errors = [.. app.Bindings.Errors];
        Assert.True(errors.Length == 0, string.Join("\n", errors.Take(5)));
    }

    [Fact]
    public async Task Every_navigation_key_in_the_shortcut_list_exists()
    {
        await app.RunAsync(() =>
        {
            var shell = app.Get<ShellViewModel>();
            foreach (var key in new[] { "dashboard", "plan", "day", "person", "time", "vacation", "evaluation", "employees", "rules" })
                Assert.Contains(shell.Items, i => i.Key == key);
            return Task.CompletedTask;
        });
    }
}
