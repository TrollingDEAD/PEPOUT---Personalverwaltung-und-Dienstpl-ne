using Pepout.App.Services;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using Pepout.App.ViewModels;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.Tests;

/// <summary>Echte ViewModels gegen eine frische SQLite-Datenbank: speichern, rückgängig, automatisch füllen, tauschen, Zeiten buchen.</summary>
[Collection("App")]
public class WorkflowTests(AppFixture app)
{
    private static readonly DateOnly Monday = AppFixture.TestMonday;

    private async Task<PlanViewModel> FreshPlanAsync()
    {
        await app.ClearPlanAsync();
        return await app.RunAsync(async () =>
        {
            var plan = app.Get<PlanViewModel>();
            plan.Monday = Monday;
            await plan.LoadAsync();
            return plan;
        });
    }

    private static DayCell Cell(PlanViewModel plan, string lastName, int day) =>
        plan.Rows.First(r => r.Employee?.LastName == lastName).Cells[day];

    [Fact]
    public async Task Typing_a_shift_saves_and_undo_redo_restore_it()
    {
        var plan = await FreshPlanAsync();
        await app.RunAsync(() => { Cell(plan, "Anders", 0).Text = "9:30-18:00"; return Task.CompletedTask; });

        await AppFixture.EventuallyAsync(async () => (await app.AssignmentsAsync(Monday, Monday)).Count == 1);
        Assert.True(plan.CanUndo);

        await app.RunAsync(plan.UndoAsync);
        Assert.Empty(await app.AssignmentsAsync(Monday, Monday));
        Assert.True(plan.CanRedo);

        await app.RunAsync(plan.RedoAsync);
        var back = Assert.Single(await app.AssignmentsAsync(Monday, Monday));
        Assert.Equal(new TimeOnly(9, 30), back.Start);
    }

    [Fact]
    public async Task Fill_right_copies_a_shift_to_friday_and_one_undo_removes_all()
    {
        var plan = await FreshPlanAsync();
        await app.RunAsync(() => { Cell(plan, "Berger", 0).Text = "1"; return Task.CompletedTask; });
        await AppFixture.EventuallyAsync(async () => (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).Count == 1);

        await app.RunAsync(() => plan.FillRightAsync(Cell(plan, "Berger", 0), 4));
        Assert.Equal(5, (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).Count);

        await app.RunAsync(plan.UndoAsync);
        Assert.Single(await app.AssignmentsAsync(Monday, Monday.AddDays(6)));   // nur der ursprüngliche Eintrag bleibt
    }

    [Fact]
    public async Task Auto_fill_closes_staffing_gaps_and_undo_removes_exactly_those_entries()
    {
        var plan = await FreshPlanAsync();

        await app.RunAsync(async () =>
        {
            var (variants, standard) = await plan.ComputeAutoPlanAsync();
            Assert.Equal(3, variants.Count);
            await plan.ApplyAutoPlanAsync(variants[0], standard);
        });
        var filled = await app.AssignmentsAsync(Monday, Monday.AddDays(6));
        Assert.NotEmpty(filled);

        await app.RunAsync(plan.UndoAsync);
        Assert.Empty(await app.AssignmentsAsync(Monday, Monday.AddDays(6)));
    }

    [Fact]
    public async Task Swapping_two_shifts_exchanges_them_and_can_be_undone()
    {
        var plan = await FreshPlanAsync();
        await app.RunAsync(() => { Cell(plan, "Clemens", 1).Text = "1"; Cell(plan, "Dorn", 1).Text = "2"; return Task.CompletedTask; });
        await AppFixture.EventuallyAsync(async () => (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).Count == 2);

        await app.RunAsync(async () =>
        {
            var cell = Cell(plan, "Clemens", 1);
            var option = plan.SwapOptions(cell).First(o => o.Other.LastName == "Dorn");
            await plan.SwapAsync(cell, option);
        });

        var emps = await app.EmployeesAsync();
        var byName = (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).ToDictionary(a => emps.First(e => e.Id == a.EmployeeId).LastName);
        Assert.Equal(new TimeOnly(11, 30), byName["Clemens"].Start);   // Spät
        Assert.Equal(new TimeOnly(9, 30), byName["Dorn"].Start);       // Früh

        await app.RunAsync(plan.UndoAsync);
        var after = (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).ToDictionary(a => emps.First(e => e.Id == a.EmployeeId).LastName);
        Assert.Equal(new TimeOnly(9, 30), after["Clemens"].Start);
    }

    [Fact]
    public async Task Time_tracking_books_several_entries_per_day_and_closing_the_week_books_the_plan()
    {
        await FreshPlanAsync();
        var plan = app.Get<PlanViewModel>();
        await app.RunAsync(() => { Cell(plan, "Anders", 0).Text = "9:30-18:00"; Cell(plan, "Anders", 1).Text = "9:30-18:00"; return Task.CompletedTask; });
        await AppFixture.EventuallyAsync(async () => (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).Count == 2);

        var time = app.Get<TimeTrackingViewModel>();
        await app.RunAsync(async () => { time.Monday = Monday; await time.LoadAsync(); });
        Assert.Equal(2, time.Rows.SelectMany(r => r.Cells).Count(c => c.State == TimeState.Open));

        // Geteilter Dienst am Montag: zwei Buchungen
        await app.RunAsync(async () =>
        {
            time.Select(time.Rows.First(r => r.Employee.LastName == "Anders").Cells[0]);
            time.Items.Clear();
            time.Items.Add(new BookingItem { StartText = "9:00", EndText = "13:00", BreakText = "0" });
            time.Items.Add(new BookingItem { StartText = "14:00", EndText = "18:30", BreakText = "0" });
            await time.SaveDayCommand.ExecuteAsync(null);
        });
        var monday = time.Rows.First(r => r.Employee.LastName == "Anders").Cells[0];
        Assert.Equal(2, monday.Bookings.Count);
        Assert.Equal(8.5, monday.ActualHours, 3);
        Assert.Equal(TimeState.Deviation, monday.State);

        await app.RunAsync(() => time.CloseWeekCommand.ExecuteAsync(null));
        Assert.DoesNotContain(time.Rows.SelectMany(r => r.Cells), c => c.State == TimeState.Open);
    }

    [Fact]
    public async Task Vacation_request_shows_the_staffing_impact_chip()
    {
        await FreshPlanAsync();
        var vac = app.Get<VacationViewModel>();
        var emps = await app.EmployeesAsync();

        var factory = app.Get<IDbContextFactory<PepoutDbContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.VacationRequests.Add(new VacationRequest { EmployeeId = emps[0].Id, From = Monday.AddDays(14), To = Monday.AddDays(18) });
            await db.SaveChangesAsync();
        }

        await app.RunAsync(vac.LoadRequestsAsync);
        var row = Assert.Single(vac.OpenRequests);
        Assert.Contains(row.Chips, c => c.Text.StartsWith("Besetzung"));
    }

    [Fact]
    public async Task Saving_settings_keeps_custom_rules_person_rules_and_check_settings()
    {
        var branch = app.Get<BranchContext>();
        var cfg = BranchConfig.FromJson(branch.Config.ToJson());
        cfg.CustomRules.Add(new CustomRule { Id = "keep1", Name = "Samstag Kasse", Skill = "Kasse", Days = [false, false, false, false, false, true, false] });
        cfg.PersonRules.Add(new PersonRule { EmployeeId = 1, NoLate = true });
        cfg.CheckSettings["empty"] = new CheckSetting { Enabled = false };
        cfg.DayOverrides.Add(new DayOverride { Date = new DateOnly(2026, 12, 24), Closed = true, Note = "Heiligabend" });
        await app.RunAsync(() => branch.SaveConfigAsync(cfg));

        var settings = app.Get<SettingsViewModel>();
        await app.RunAsync(async () =>
        {
            await settings.LoadAsync();
            settings.OpenFrom = "09:00";                 // irgendeine Änderung in den Einstellungen
            await settings.SaveCommand.ExecuteAsync(null);
        });

        var saved = branch.Config;
        Assert.Equal(new TimeOnly(9, 0), saved.OpenFrom);
        Assert.Single(saved.CustomRules, r => r.Id == "keep1");
        Assert.Single(saved.PersonRules, r => r.NoLate);
        Assert.False(saved.CheckSettings["empty"].Enabled);
        Assert.Single(saved.DayOverrides);
    }

    [Fact]
    public async Task Publishing_marks_later_changes_and_restoring_brings_the_published_state_back()
    {
        var plan = await FreshPlanAsync();
        await app.RunAsync(() => { Cell(plan, "Anders", 0).Text = "1"; Cell(plan, "Berger", 0).Text = "2"; return Task.CompletedTask; });
        await AppFixture.EventuallyAsync(async () => (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).Count == 2);

        await app.RunAsync(() => plan.PublishCommand.ExecuteAsync(null));
        Assert.True(plan.HasPublication);
        Assert.Equal(0, plan.ChangesSincePublish);

        await app.RunAsync(() => { Cell(plan, "Anders", 0).Text = "2"; Cell(plan, "Clemens", 1).Text = "1"; return Task.CompletedTask; });
        await AppFixture.EventuallyAsync(() => Task.FromResult(plan.ChangesSincePublish == 2));
        Assert.True(Cell(plan, "Clemens", 1).ChangedSincePublish);

        var pub = await app.RunAsync(async () =>
        {
            var factory = app.Get<IDbContextFactory<PepoutDbContext>>();
            await using var db = await factory.CreateDbContextAsync();
            return await db.Publications.AsNoTracking().OrderByDescending(p => p.Version).FirstAsync();
        });
        await app.RunAsync(() => plan.RestorePublicationAsync(pub));

        Assert.Equal(0, plan.ChangesSincePublish);
        Assert.Equal(2, (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).Count);
    }

    [Fact]
    public async Task Every_plan_change_lands_in_the_audit_log_with_a_readable_summary()
    {
        var plan = await FreshPlanAsync();
        await app.RunAsync(() => { Cell(plan, "Dorn", 3).Text = "9:30-18:00"; return Task.CompletedTask; });
        await AppFixture.EventuallyAsync(async () => (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).Count == 1);

        var factory = app.Get<IDbContextFactory<PepoutDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var entry = await db.AuditLog.AsNoTracking().Where(a => a.Entity == "ShiftAssignment").OrderByDescending(a => a.Id).FirstAsync();

        Assert.Equal("Angelegt", entry.Action);
        Assert.Contains("Dorn", entry.Summary);
        Assert.Contains("09:30", entry.Summary);
        Assert.False(string.IsNullOrWhiteSpace(entry.User));
    }

    [Fact]
    public async Task Accounts_authenticate_with_hashed_passwords_and_keep_one_manager()
    {
        var auth = new AuthService(app.Get<IDbContextFactory<PepoutDbContext>>());
        var boss = await auth.CreateAsync("chef", "geheim123", UserRole.Manager);
        var helper = await auth.CreateAsync("helfer", "nochgeheimer", UserRole.Viewer);

        Assert.NotNull(await auth.AuthenticateAsync("chef", "geheim123"));
        Assert.Null(await auth.AuthenticateAsync("chef", "falsch"));
        Assert.Null(await auth.AuthenticateAsync("unbekannt", "geheim123"));
        Assert.True(await auth.WouldLockOutAsync(boss.Id, deactivate: true, newRole: null));           // einziger Manager darf nicht gesperrt werden
        Assert.False(await auth.WouldLockOutAsync(helper.Id, deactivate: true, newRole: null));

        var factory = app.Get<IDbContextFactory<PepoutDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        Assert.DoesNotContain("geheim", (await db.Users.AsNoTracking().FirstAsync(u => u.Name == "chef")).PasswordHash);
        db.Users.RemoveRange(db.Users);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_viewer_cannot_change_the_plan_and_sees_no_sensitive_pages()
    {
        var plan = await FreshPlanAsync();
        CurrentUser.SignIn(new AppUser { Name = "gast", Role = UserRole.Viewer });
        try
        {
            await app.RunAsync(() => { Cell(plan, "Fuchs", 0).Text = "1"; return Task.CompletedTask; });
            await Task.Delay(300);
            Assert.Empty(await app.AssignmentsAsync(Monday, Monday.AddDays(6)));
            Assert.Contains("Lesezugriff", plan.Message);

            Assert.False(CurrentUser.CanOpen("pay"));
            Assert.False(CurrentUser.CanOpen("sick"));
            Assert.False(CurrentUser.CanOpen("settings"));
            Assert.True(CurrentUser.CanOpen("plan"));
        }
        finally { CurrentUser.SignOut(); }
        Assert.True(CurrentUser.CanOpen("pay"));
    }

    [Fact]
    public async Task Swap_board_hands_a_shift_over_after_checking_the_rules()
    {
        var plan = await FreshPlanAsync();
        await app.RunAsync(() => { Cell(plan, "Anders", 2).Text = "1"; return Task.CompletedTask; });
        await AppFixture.EventuallyAsync(async () => (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).Count == 1);

        var emps = await app.EmployeesAsync();
        var board = app.Get<SwapBoardViewModel>();
        await app.RunAsync(async () =>
        {
            await board.LoadAsync();
            board.OfferEmployee = board.Employees.First(e => e.LastName == "Anders");
            board.OfferDate = Monday.AddDays(2).ToDateTime(TimeOnly.MinValue);
            board.OfferNote = "Arzttermin";
            await board.CreateOfferCommand.ExecuteAsync(null);
        });
        var card = Assert.Single(board.Offers);
        Assert.Equal("Arzttermin", card.Note);

        card.NewInterested = board.Employees.First(e => e.LastName == "Berger");
        await app.RunAsync(() => board.AddInterestedCommand.ExecuteAsync(card));
        var row = Assert.Single(board.Offers.Single().Interested);
        Assert.True(row.IsClean, row.Verdict);

        await app.RunAsync(() => board.AcceptCommand.ExecuteAsync(row));

        var after = await app.AssignmentsAsync(Monday, Monday.AddDays(6));
        var shift = Assert.Single(after);
        Assert.Equal(emps.First(e => e.LastName == "Berger").Id, shift.EmployeeId);
        Assert.Empty(board.Offers);   // übernommene Angebote verschwinden aus der offenen Liste
    }

    [Fact]
    public async Task Data_version_changes_with_every_save_so_cached_evaluations_refresh()
    {
        var before = DataVersion.Current;
        var plan = await FreshPlanAsync();
        await app.RunAsync(() => { Cell(plan, "Fuchs", 2).Text = "2"; return Task.CompletedTask; });
        await AppFixture.EventuallyAsync(async () => (await app.AssignmentsAsync(Monday, Monday.AddDays(6))).Count == 1);

        Assert.True(DataVersion.Current > before);
        var weeks = app.Get<WeekRepository>();
        var range = await weeks.LoadRangeAsync(app.Get<BranchContext>().Id, Monday, Monday.AddDays(6));
        Assert.Single(range);
    }
}
