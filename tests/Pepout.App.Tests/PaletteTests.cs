using Pepout.App.Services;
using Pepout.App.ViewModels;
using Pepout.Core.Models;

namespace Pepout.App.Tests;

/// <summary>Befehlspalette: Suche, Treffer-Reihenfolge und Sprung auf Wochen.</summary>
[Collection("App")]
public class PaletteTests(AppFixture app)
{
    private static readonly List<PaletteItem> Sample =
    [
        new("Wochenplan", "Seite · PLANEN", () => Task.CompletedTask, 30),
        new("Urlaub", "Seite · ABWESENHEIT", () => Task.CompletedTask, 30),
        new("Frau Weber", "Einzelplan · Kasse", () => Task.CompletedTask, 15),
        new("Herr Weber", "Im Wochenplan zeigen · Lager", () => Task.CompletedTask, 12),
        new("Frau Berger", "Einzelplan · Kasse", () => Task.CompletedTask, 15),
    ];

    [Fact]
    public void Search_needs_all_words_and_prefers_matches_at_the_start_of_the_title()
    {
        var hits = CommandPaletteService.Filter(Sample, "we");
        Assert.Equal(["Frau Weber", "Herr Weber"], hits.Take(2).Select(h => h.Title));   // Wortanfang im Titel schlägt einen Treffer nur im Untertitel
        Assert.Equal("Urlaub", hits[^1].Title);                                           // „ABWESENHEIT“ enthält „we“, zählt aber am wenigsten

        var two = CommandPaletteService.Filter(Sample, "weber kasse");
        Assert.Equal("Frau Weber", Assert.Single(two).Title);

        Assert.Empty(CommandPaletteService.Filter(Sample, "gibtesnicht"));
    }

    [Fact]
    public void Empty_query_lists_the_pages()
    {
        var hits = CommandPaletteService.Filter(Sample, "");
        Assert.All(hits, h => Assert.StartsWith("Seite", h.Subtitle));
    }

    [Fact]
    public async Task Week_and_date_input_become_jump_targets_and_run_against_the_plan()
    {
        var palette = app.Get<CommandPaletteService>();
        var plan = app.Get<PlanViewModel>();

        var kw = Assert.Single(palette.Dynamic("KW 10"));
        Assert.StartsWith("KW 10", kw.Title);
        await app.RunAsync(kw.Run);
        Assert.Equal(10, Pepout.Core.Planning.WeekMath.IsoWeek(plan.Monday));

        var date = palette.Dynamic("24.12.2026");
        Assert.Equal(2, date.Count);
        await app.RunAsync(date[1].Run);
        Assert.Equal(new DateOnly(2026, 12, 21), plan.Monday);

        Assert.Empty(palette.Dynamic("irgendwas"));
        Assert.Empty(palette.Dynamic("KW 99"));
    }

    [Fact]
    public async Task All_items_include_pages_people_and_actions()
    {
        var all = await app.RunAsync(() => app.Get<CommandPaletteService>().AllAsync());

        Assert.Contains(all, i => i.Title == "Wochenplan" && i.Subtitle.StartsWith("Seite"));
        Assert.Contains(all, i => i.Title.Contains("Anders") && i.Subtitle.StartsWith("Einzelplan"));
        Assert.Contains(all, i => i.Title == "Automatisch füllen");
    }
}
