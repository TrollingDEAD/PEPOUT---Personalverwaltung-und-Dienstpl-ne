using System.Windows;
using System.Windows.Threading;
using Pepout.App.ViewModels;

namespace Pepout.App.Tests;

/// <summary>Öffnet jede Seite im echten Hauptfenster und prüft, dass sie ohne Ausnahme und ohne Bindungsfehler lädt.</summary>
[Collection("App")]
public class PageSmokeTests(AppFixture app)
{
    public static IEnumerable<object[]> Pages() =>
        new[] { "dashboard", "plan", "day", "person", "standard", "wishes", "skills", "rules", "vacation", "sick", "time", "pay", "scenario", "audit", "swaps", "evaluation", "posting", "employees", "settings" }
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
    public async Task Auto_plan_publication_and_palette_windows_load_without_errors()
    {
        await app.RunAsync(async () =>
        {
            lock (app.Bindings.Errors) app.Bindings.Errors.Clear();
            var date = new DateOnly(2026, 3, 2);
            var emp = (await app.EmployeesAsync())[0];
            var entry = new Pepout.Core.Planning.ShiftEntry(Pepout.Core.Models.AssignmentKind.Work, new TimeOnly(9, 30), new TimeOnly(18, 0), 30);
            var change = new Pepout.Core.Planning.AutoChange(emp.Id, date, entry, "Test", false, "Soll 40 · bisher 0 → 8 Std");
            var result = new Pepout.Core.Planning.AutoPlanResult([change], [], []);
            var variant = new Pepout.Core.Planning.AutoPlanVariant("Ausgewogen", "Beschreibung", result, new Pepout.Core.Planning.AutoPlanMetrics(0, 1.5, 0, 2));
            var auto = new AutoPlanWindow([variant, variant, variant], new Dictionary<int, string> { [emp.Id] = emp.DisplayName }, "A", _ => Task.CompletedTask);
            auto.Measure(new Size(1000, 700));

            var pub = new Pepout.Core.Models.PlanPublication { Version = 1, PublishedAt = DateTime.Now, PublishedBy = "Test", Note = "x" };
            var pubWindow = new PublicationsWindow("KW 10", [pub], _ => 0, _ => Task.CompletedTask);
            pubWindow.Measure(new Size(760, 520));

            var palette = new CommandPaletteWindow(app.Get<Pepout.App.Services.CommandPaletteService>());
            palette.Measure(new Size(620, 400));
            await auto.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        });

        string[] errors;
        lock (app.Bindings.Errors) errors = [.. app.Bindings.Errors];
        Assert.True(errors.Length == 0, string.Join("\n", errors.Take(5)));
    }

    [Fact]
    public async Task Pdf_and_png_export_produce_valid_files()
    {
        var dir = System.IO.Path.Combine(TestEnvironment.DataDir, "export");
        System.IO.Directory.CreateDirectory(dir);
        await app.RunAsync(() =>
        {
            var element = new System.Windows.Controls.Border
            {
                Width = 600, Height = 300, Background = System.Windows.Media.Brushes.White,
                Child = new System.Windows.Controls.TextBlock { Text = "Dienstplan Test", FontSize = 30, Foreground = System.Windows.Media.Brushes.Black },
            };
            Pepout.App.Services.PdfExport.Save(element, System.IO.Path.Combine(dir, "t.pdf"), a3: false, landscape: true, "Test");
            Pepout.App.Services.PdfExport.SaveAsImage(element, System.IO.Path.Combine(dir, "bild.pdf"), a3: false, landscape: true, "Test");
            Pepout.App.Services.ImageExport.SavePng(Pepout.App.Services.ImageExport.Render(element), System.IO.Path.Combine(dir, "t.png"));
            return Task.CompletedTask;
        });

        var pdf = await System.IO.File.ReadAllBytesAsync(System.IO.Path.Combine(dir, "t.pdf"));
        Assert.True(pdf.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        var text = System.Text.Encoding.Latin1.GetString(pdf);
        Assert.DoesNotContain("/DCTDecode", text);                       // Vektor, kein Bild
        Assert.Contains("%%EOF", text);
        var content = PdfTestHelper.PageContent(pdf);
        Assert.Contains("(Dienstplan Test) Tj", content);                // echter Text: durchsuchbar
        Assert.Contains("1 1 1 rg", content);                                // weiße Fläche als Vektor
        Assert.True(pdf.Length < 20_000, "Vektor-PDF sollte klein sein");
        Assert.Contains("/MediaBox [0 0 841.89 595.28]", text);   // A4 quer
        // Kreuztabelle: der Startpunkt der xref-Tabelle stimmt
        var startxref = int.Parse(text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        Assert.Equal("xref", text.Substring(startxref, 4));
        var imagePdf = System.Text.Encoding.Latin1.GetString(await System.IO.File.ReadAllBytesAsync(System.IO.Path.Combine(dir, "bild.pdf")));
        Assert.Contains("/DCTDecode", imagePdf);                          // Rückfall: Bild mit Textebene
        Assert.Contains("(Dienstplan Test) Tj", imagePdf);
        var png = await System.IO.File.ReadAllBytesAsync(System.IO.Path.Combine(dir, "t.png"));
        Assert.Equal(0x89, png[0]);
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
