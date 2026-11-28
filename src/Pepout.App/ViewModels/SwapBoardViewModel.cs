using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Pepout.App.Services;
using Pepout.Core.Models;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.ViewModels;

public partial class InterestedRow(int employeeId, string name, string verdict, Brush brush, bool isClean) : ObservableObject
{
    public int EmployeeId { get; } = employeeId;
    public string Name { get; } = name;
    public string Verdict { get; } = verdict;
    public Brush Brush { get; } = brush;
    public bool IsClean { get; } = isClean;
}

public partial class OfferCard(SwapOffer offer, string who, string shift) : ObservableObject
{
    public SwapOffer Offer { get; } = offer;
    public string Who { get; } = who;
    public string Title => $"{Who} · {Offer.Date:dddd, dd.MM.}";
    public string Shift { get; } = shift;
    public string Note => Offer.Note;
    public bool HasNote => !string.IsNullOrWhiteSpace(Offer.Note);
    public bool IsOpen => Offer.Status == SwapOfferStatus.Open;
    public string StatusText => Offer.Status switch { SwapOfferStatus.Taken => "übernommen", SwapOfferStatus.Cancelled => "zurückgezogen", _ => "offen" };
    public ObservableCollection<InterestedRow> Interested { get; } = [];
    public bool HasInterested => Interested.Count > 0;
    [ObservableProperty] private Employee? _newInterested;
}

/// <summary>
/// Tauschbörse: Dienste, die jemand abgeben möchte. Interessierte werden eingetragen (z. B. weil sie sich gemeldet haben),
/// PEPOUT prüft die Regeln für jede Übernahme, die Leitung bestätigt mit einem Klick.
/// </summary>
public partial class SwapBoardViewModel(IDbContextFactory<PepoutDbContext> dbFactory, WeekRepository weeks, BranchContext branch) : ObservableObject, IPage
{
    [ObservableProperty] private Employee? _offerEmployee;
    [ObservableProperty] private DateTime _offerDate = DateTime.Today.AddDays(1);
    [ObservableProperty] private string _offerNote = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _showClosed;

    public ObservableCollection<Employee> Employees { get; } = [];
    public ObservableCollection<OfferCard> Offers { get; } = [];

    partial void OnShowClosedChanged(bool value) => _ = LoadAsync();

    public Task OnShownAsync() => LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var all = await weeks.LoadEmployeesAsync(branch.Id);
        var byId = all.ToDictionary(e => e.Id);
        Employees.Clear();
        foreach (var e in all.OrderBy(e => e.LastName, StringComparer.CurrentCulture)) Employees.Add(e);
        OfferEmployee ??= Employees.FirstOrDefault();

        await using var db = await dbFactory.CreateDbContextAsync();
        var since = DateOnly.FromDateTime(DateTime.Today.AddDays(-14));
        var offers = await db.SwapOffers.AsNoTracking().Where(o => o.BranchId == branch.Id && (o.Status == SwapOfferStatus.Open || (ShowClosed && o.Date >= since)))
            .OrderBy(o => o.Date).ToListAsync();

        Offers.Clear();
        foreach (var o in offers)
        {
            var who = byId.TryGetValue(o.EmployeeId, out var e) ? e.DisplayName : "?";
            var entry = await db.Assignments.AsNoTracking().FirstOrDefaultAsync(a => a.EmployeeId == o.EmployeeId && a.Date == o.Date);
            var card = new OfferCard(o, who, entry is null ? "(Dienst nicht mehr im Plan)" : ShiftParser.Format(entry.ToEntry()));
            if (o.Status == SwapOfferStatus.Open && entry is { IsWork: true }) await FillInterestedAsync(card, byId);
            else foreach (var id in o.Interested.Where(byId.ContainsKey)) card.Interested.Add(new InterestedRow(id, byId[id].DisplayName, "", Palette.Mid, false));
            Offers.Add(card);
        }
    }

    /// <summary>Prüft für jede interessierte Person, ob die Übernahme gegen Regeln verstößt.</summary>
    private async Task FillInterestedAsync(OfferCard card, Dictionary<int, Employee> byId)
    {
        if (card.Offer.Interested.Count == 0) return;
        var monday = WeekMath.MondayOf(card.Offer.Date);
        var data = await weeks.LoadAsync(branch.Id, monday);
        var ctx = new WeekContext(monday, branch.Config, data.Employees, data.Assignments, data.Extras, data.Before);
        var options = ShiftSwapper.Options(ctx, card.Offer.EmployeeId, card.Offer.Date).ToDictionary(o => o.Other.Id);
        foreach (var id in card.Offer.Interested.Where(byId.ContainsKey))
        {
            if (!options.TryGetValue(id, out var opt))
            {
                card.Interested.Add(new InterestedRow(id, byId[id].DisplayName, "kann den Dienst nicht übernehmen (z. B. abwesend)", Palette.Error, false));
                continue;
            }
            var (text, brush) = opt.IsClean ? ("keine neuen Verstöße", Palette.Ok)
                : (string.Join(" · ", opt.Problems.Take(2)), opt.Worst == CheckSeverity.Error ? Palette.Error : Palette.Warn);
            card.Interested.Add(new InterestedRow(id, byId[id].DisplayName, text, brush, opt.IsClean));
        }
    }

    [RelayCommand]
    private async Task CreateOfferAsync()
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        if (OfferEmployee is null) { Message = "Bitte eine Person wählen."; return; }
        var date = DateOnly.FromDateTime(OfferDate);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var entry = await db.Assignments.AsNoTracking().FirstOrDefaultAsync(a => a.EmployeeId == OfferEmployee.Id && a.Date == date);
            if (entry is not { IsWork: true }) { Message = $"{OfferEmployee.DisplayName} hat am {date:dd.MM.} keinen Dienst im Plan."; return; }
            if (await db.SwapOffers.AnyAsync(o => o.EmployeeId == OfferEmployee.Id && o.Date == date && o.Status == SwapOfferStatus.Open)) { Message = "Dieser Dienst steht schon in der Börse."; return; }
            db.SwapOffers.Add(new SwapOffer { BranchId = branch.Id, EmployeeId = OfferEmployee.Id, Date = date, Note = OfferNote.Trim(), CreatedAt = DateTime.Now });
            await db.SaveChangesAsync();
        }
        OfferNote = "";
        Message = "Dienst in die Börse gestellt.";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AddInterestedAsync(OfferCard? card)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        if (card?.NewInterested is not { } who) { Message = "Bitte zuerst eine interessierte Person wählen."; return; }
        if (who.Id == card.Offer.EmployeeId) { Message = "Der Dienst gehört dieser Person schon."; return; }
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var o = await db.SwapOffers.FirstAsync(x => x.Id == card.Offer.Id);
            o.Interested = [.. o.Interested, who.Id];
            await db.SaveChangesAsync();
        }
        await LoadAsync();
    }

    /// <summary>Übergibt den Dienst an die gewählte Person; deren bisheriger Eintrag (Frei oder nichts) geht an die abgebende Person.</summary>
    [RelayCommand]
    private async Task AcceptAsync(InterestedRow? row)
    {
        if (!CurrentUser.CanEdit) { Message = CurrentUser.ReadOnlyMessage; return; }
        var card = Offers.FirstOrDefault(c => c.Interested.Contains(row!));
        if (row is null || card is null) return;
        if (!row.IsClean)
        {
            var ask = Dialogs.Show($"Die Übernahme durch {row.Name} verursacht:\n{row.Verdict}\n\nTrotzdem übergeben?", "Dienst übergeben", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
            if (ask != System.Windows.MessageBoxResult.Yes) return;
        }

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var date = card.Offer.Date;
            var mine = await db.Assignments.FirstAsync(a => a.EmployeeId == card.Offer.EmployeeId && a.Date == date);
            var theirs = await db.Assignments.FirstOrDefaultAsync(a => a.EmployeeId == row.EmployeeId && a.Date == date);
            var mineEntry = mine.ToEntry();
            var theirEntry = theirs?.ToEntry();

            if (theirs is null) db.Assignments.Add(theirs = new ShiftAssignment { EmployeeId = row.EmployeeId, Date = date });
            theirs.Apply(mineEntry);
            if (theirEntry is { Kind: not AssignmentKind.Unplanned }) mine.Apply(theirEntry); else db.Assignments.Remove(mine);

            var offer = await db.SwapOffers.FirstAsync(o => o.Id == card.Offer.Id);
            offer.Status = SwapOfferStatus.Taken;
            offer.TakenByEmployeeId = row.EmployeeId;
            await db.SaveChangesAsync();
        }
        Message = $"Dienst an {row.Name} übergeben – der Plan ist angepasst.";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task WithdrawAsync(OfferCard? card)
    {
        if (card is null || !CurrentUser.CanEdit) return;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.SwapOffers.FirstAsync(o => o.Id == card.Offer.Id)).Status = SwapOfferStatus.Cancelled;
            await db.SaveChangesAsync();
        }
        await LoadAsync();
    }
}
