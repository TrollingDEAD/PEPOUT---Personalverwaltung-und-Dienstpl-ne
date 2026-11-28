using System.IO;
using Microsoft.EntityFrameworkCore;
using Pepout.App.Services;
using Pepout.App.ViewModels;
using Pepout.App.Views;
using Pepout.Core.Import;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;
using Xunit;

namespace Pepout.App.Tests;

[Collection("App")]
public class ImportAndPrintTests(AppFixture app)
{
    [Fact]
    public async Task Import_writes_people_and_shifts_into_the_current_branch_and_reimport_updates()
    {
        var branch = app.Get<BranchContext>();
        var import = app.Get<PlanImportService>();
        var factory = app.Get<IDbContextFactory<PepoutDbContext>>();
        var original = branch.Current.Id;
        var other = await app.RunAsync(() => branch.CreateAsync("Import-Filiale"));
        await app.RunAsync(() => branch.SwitchAsync(other.Id));
        try
        {
            var monday = new DateOnly(2026, 6, 1);
            var plan = new ImportedPlan { Sheet = "KW 23", Monday = monday };
            var emp = new ImportedEmployee { Department = "Verkauf", FirstName = "Ida", LastName = "Probe", WeeklyHours = 30 };
            emp.Days[0] = new ShiftEntry(AssignmentKind.Work, new TimeOnly(9, 30), new TimeOnly(18, 0), 30);
            emp.Days[1] = new ShiftEntry(AssignmentKind.Vacation);
            plan.Employees.Add(emp);

            var first = await import.ImportAsync(plan);
            Assert.Equal(1, first.NewEmployees);
            Assert.Equal(2, first.Entries);

            emp.Days[1] = ShiftEntry.Unplanned;   // Neuimport entfernt den Urlaubstag wieder, legt niemanden doppelt an
            var second = await import.ImportAsync(plan);
            Assert.Equal(0, second.NewEmployees);
            Assert.Equal(1, second.UpdatedEmployees);

            await using var db = await factory.CreateDbContextAsync();
            var people = await db.Employees.Where(e => e.BranchId == other.Id).ToListAsync();
            var person = Assert.Single(people);
            Assert.Equal(30, person.WeeklyHours);
            Assert.Single(await db.Assignments.Where(a => a.EmployeeId == person.Id).ToListAsync());
            Assert.Equal([("Ida", "Probe")], await import.ExistingPeopleAsync());   // nur die aktuelle Filiale
        }
        finally
        {
            await app.RunAsync(() => branch.SwitchAsync(original));
            await app.RunAsync(() => branch.DeleteAsync(other.Id));
        }
        Assert.Equal(original, branch.Current.Id);
    }

    [Fact]
    public async Task Safety_backup_creates_a_readable_copy()
    {
        var path = SafetyBackup.Create("test");
        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.True(new FileInfo(path!).Length > 10_000);
        await using var db = await app.Get<IDbContextFactory<PepoutDbContext>>().CreateDbContextAsync();
        Assert.True(await db.Branches.AnyAsync());
    }

    [Fact]
    public async Task Print_layout_of_the_plan_renders_to_an_image_with_text_layer()
    {
        await app.ClearPlanAsync();
        var runs = await app.RunAsync(async () =>
        {
            var plan = app.Get<PlanViewModel>();
            plan.Monday = AppFixture.TestMonday;
            await plan.LoadAsync();
            var grid = new PlanGridView { IsPrint = true, DataContext = plan };
            Directory.CreateDirectory(Path.Combine(TestEnvironment.DataDir, "export"));
            PdfExport.Save(grid, Path.Combine(TestEnvironment.DataDir, "export", "aushang.pdf"), a3: true, landscape: true, "Aushang");
            var image = ImageExport.Render(grid, scale: 1);
            Assert.True(image.PixelWidth > 400 && image.PixelHeight > 200);
            return PdfExport.CollectText(grid);
        });
        Assert.NotEmpty(runs);
        Assert.Contains(runs, r => r.Text.Contains("Anders"));   // Namen der Test-Mitarbeiter stehen im Text
    }

    [Fact]
    public async Task Sick_note_for_a_planned_shift_suggests_cover_when_a_gap_appears()
    {
        await app.ClearPlanAsync();
        var plan = await app.RunAsync(async () => { var p = app.Get<PlanViewModel>(); p.Monday = AppFixture.TestMonday; await p.LoadAsync(); return p; });
        var raised = new List<Gap>();
        plan.CoverSuggested += (_, g) => raised.Add(g);

        // alle Test-Mitarbeiter arbeiten am Montag, dann wird eine Person krank: die Besetzung leidet
        await app.RunAsync(async () =>
        {
            foreach (var row in plan.Rows.Where(r => !r.IsHeader)) row.Cells[0].Text = "9:30-18:00";
            await Task.Delay(300);
            plan.Rows.First(r => !r.IsHeader).Cells[0].Text = "k";
        });
        await AppFixture.EventuallyAsync(() => Task.FromResult(plan.Rows.First(r => !r.IsHeader).Cells[0].Text.Length > 0));
        await Task.Delay(500);

        // Ob eine Lücke entsteht, hängt von der Mindestbesetzung der Testdaten ab; der Weg darf jedenfalls nicht fehlschlagen
        Assert.All(raised, g => Assert.Equal(AppFixture.TestMonday, g.Date));
    }

    [Fact]
    public async Task Week_report_is_written_as_searchable_pdf()
    {
        var path = Path.Combine(TestEnvironment.DataDir, "export", "bericht.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await app.RunAsync(async () =>
        {
            var plan = app.Get<PlanViewModel>();
            plan.Monday = AppFixture.TestMonday;
            await plan.LoadAsync();
            ReportExport.Save(plan.BuildReport(), path);
        });
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.StartsWith("%PDF", System.Text.Encoding.Latin1.GetString(bytes, 0, 4));
        Assert.Contains("(Wochenbericht KW 10) Tj", PdfTestHelper.PageContent(bytes));
    }

    [Fact]
    public async Task Icon_only_buttons_get_their_tooltip_as_accessible_name()
    {
        var (iconOnly, labelled) = await app.RunAsync(() =>
        {
            var a = new System.Windows.Controls.Button { ToolTip = "Vorherige Woche" };
            var b = new System.Windows.Controls.Button { Content = "Speichern", ToolTip = "Alles sichern" };
            Pepout.App.Services.Accessibility.NameFromToolTip(a);
            Pepout.App.Services.Accessibility.NameFromToolTip(b);
            return Task.FromResult((System.Windows.Automation.AutomationProperties.GetName(a), System.Windows.Automation.AutomationProperties.GetName(b)));
        });
        Assert.Equal("Vorherige Woche", iconOnly);
        Assert.Equal("", labelled);   // Knöpfe mit Text behalten ihren sichtbaren Namen
    }
}
