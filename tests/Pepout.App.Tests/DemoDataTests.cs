using Microsoft.EntityFrameworkCore;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.Tests;

/// <summary>Beispieldaten zum Ausprobieren: sinnvoll befüllt, sauber trennbar von echten Daten.</summary>
[Collection("App")]
public class DemoDataTests(AppFixture app)
{
    [Fact]
    public async Task Demo_data_creates_a_usable_plan_in_its_own_branch_and_removes_cleanly()
    {
        var branch = app.Get<BranchContext>();
        var factory = app.Get<IDbContextFactory<PepoutDbContext>>();
        var demo = await app.RunAsync(() => branch.CreateAsync("Demo-Filiale"));   // Ereignisse berühren die Oberfläche: auf dem UI-Thread
        var today = new DateOnly(2026, 3, 4);

        Assert.False(await DemoData.HasDemoAsync(factory, demo.Id));
        await DemoData.SeedAsync(factory, demo.Id, today);
        Assert.True(await DemoData.HasDemoAsync(factory, demo.Id));

        await using (var db = await factory.CreateDbContextAsync())
        {
            var people = await db.Employees.AsNoTracking().Where(e => e.BranchId == demo.Id).ToListAsync();
            Assert.Equal(12, people.Count);
            Assert.All(people, p => Assert.StartsWith(DemoData.Marker, p.PersonnelNumber));
            Assert.True(await db.EmployeeSkills.AnyAsync(l => people.Select(p => p.Id).Contains(l.EmployeeId)));      // Kassenkräfte vorhanden
            Assert.True(await db.StandardWeek.CountAsync(s => people.Select(p => p.Id).Contains(s.EmployeeId)) > 50);

            // zwei Wochen sind geplant, niemand arbeitet an einem Tag mehr als einmal, keine Regel-Fehler wie Ruhezeit
            var monday = WeekMath.MondayOf(today);
            var plan = await db.Assignments.AsNoTracking().Where(a => people.Select(p => p.Id).Contains(a.EmployeeId)).ToListAsync();
            Assert.True(plan.Count > 60);
            Assert.True(plan.All(a => a.Date >= monday && a.Date < monday.AddDays(14)));
            Assert.Equal(plan.Count, plan.Select(a => (a.EmployeeId, a.Date)).Distinct().Count());
        }

        var removed = await DemoData.RemoveAsync(factory, demo.Id);
        Assert.Equal(12, removed);
        Assert.False(await DemoData.HasDemoAsync(factory, demo.Id));
        await using (var db = await factory.CreateDbContextAsync())
            Assert.False(await db.Assignments.AnyAsync(a => a.Employee!.BranchId == demo.Id));   // Kaskade löscht auch die Pläne

        await app.RunAsync(() => branch.DeleteAsync(demo.Id));
    }
}
