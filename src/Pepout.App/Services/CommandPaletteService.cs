using System.Globalization;
using System.Text.RegularExpressions;
using Pepout.App.ViewModels;
using Pepout.Core.Planning;
using Pepout.Data;

namespace Pepout.App.Services;

public record PaletteItem(string Title, string Subtitle, Func<Task> Run, int Weight = 0);

/// <summary>Befehlspalette (Strg+K): Seiten, Personen, Wochen und Aktionen per Tippen finden und ausführen.</summary>
public class CommandPaletteService(ShellViewModel shell, WeekRepository weeks, BranchContext branch, PlanViewModel plan, PersonPlanViewModel person)
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public async Task<IReadOnlyList<PaletteItem>> AllAsync()
    {
        var items = new List<PaletteItem>();

        foreach (var nav in shell.Items)
            items.Add(new PaletteItem(nav.Title, "Seite · " + nav.Group, () => { shell.Navigate(nav.Key); return Task.CompletedTask; }, 30));

        // Aktionen
        if (CurrentUser.CanEdit)
        {
            items.Add(new PaletteItem("Automatisch füllen", "Aktion · aktuelle Woche im Wochenplan", async () => { shell.Navigate("plan"); await plan.AutoFillCommand.ExecuteAsync(null); }, 20));
            items.Add(new PaletteItem("Plan veröffentlichen", "Aktion · Stand der Woche festhalten", async () => { shell.Navigate("plan"); await plan.PublishCommand.ExecuteAsync(null); }, 20));
        }
        items.Add(new PaletteItem("Heute", "Aktion · Wochenplan auf diese Woche", async () => { shell.Navigate("plan"); await plan.TodayCommand.ExecuteAsync(null); }, 10));

        // Personen: Einzelplan oder Wochenplan
        if (CurrentUser.CanOpen("employees") || CurrentUser.Role >= Pepout.Core.Models.UserRole.Viewer)
            foreach (var e in await weeks.LoadEmployeesAsync(branch.Id))
            {
                var emp = e;
                var dept = e.Department?.Name ?? "";
                items.Add(new PaletteItem(e.DisplayName, $"Einzelplan · {dept}", async () => { shell.Navigate("person"); await person.ShowEmployeeAsync(emp.Id); }, 15));
                items.Add(new PaletteItem(e.DisplayName, $"Im Wochenplan zeigen · {dept}", () => { plan.Filter = emp.DisplayName; shell.Navigate("plan"); return Task.CompletedTask; }, 12));
            }
        return items;
    }

    /// <summary>Gibt zusätzlich Treffer für eingetippte Wochen oder Daten zurück: „KW 24“, „24.12.“, „12.03.2026“.</summary>
    public IReadOnlyList<PaletteItem> Dynamic(string query)
    {
        var list = new List<PaletteItem>();
        var q = query.Trim();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var kw = Regex.Match(q, @"^(?:kw|woche)\s*(\d{1,2})$", RegexOptions.IgnoreCase);
        if (kw.Success && int.Parse(kw.Groups[1].Value) is >= 1 and <= 53 and var week)
        {
            var monday = System.Globalization.ISOWeek.ToDateTime(today.Year, Math.Min(week, System.Globalization.ISOWeek.GetWeeksInYear(today.Year)), DayOfWeek.Monday);
            var m = DateOnly.FromDateTime(monday);
            list.Add(new PaletteItem($"KW {week} {today.Year}", $"Wochenplan · {m:dd.MM.} – {m.AddDays(6):dd.MM.}", async () => { plan.Monday = m; shell.Navigate("plan"); await plan.LoadAsync(); }, 100));
        }

        var date = Regex.Match(q, @"^(\d{1,2})\.(\d{1,2})\.(\d{2,4})?$");
        if (date.Success)
        {
            var year = date.Groups[3].Success ? int.Parse(date.Groups[3].Value) : today.Year;
            if (year < 100) year += 2000;
            if (DateOnly.TryParse($"{date.Groups[1].Value}.{date.Groups[2].Value}.{year}", De, out var d))
            {
                var m = WeekMath.MondayOf(d);
                list.Add(new PaletteItem($"{d:dddd, dd.MM.yyyy}", "Tagesansicht", () => { shell.Navigate("day"); return Task.CompletedTask; }, 100));
                list.Add(new PaletteItem($"Woche mit dem {d:dd.MM.yyyy}", $"Wochenplan · KW {WeekMath.IsoWeek(d)}", async () => { plan.Monday = m; shell.Navigate("plan"); await plan.LoadAsync(); }, 100));
            }
        }
        return list;
    }

    /// <summary>Alle Suchbegriffe müssen vorkommen; Treffer am Wortanfang zählen mehr.</summary>
    public static IReadOnlyList<PaletteItem> Filter(IReadOnlyList<PaletteItem> all, string query, int max = 12)
    {
        var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return [.. all.Where(i => i.Subtitle.StartsWith("Seite")).Take(max)];
        var scored = new List<(PaletteItem Item, int Score)>();
        foreach (var item in all)
        {
            var hay = (item.Title + " " + item.Subtitle).ToLower(De);
            var title = item.Title.ToLower(De);
            var score = item.Weight;
            var ok = true;
            foreach (var t in tokens.Select(t => t.ToLower(De)))
            {
                var at = hay.IndexOf(t, StringComparison.Ordinal);
                if (at < 0) { ok = false; break; }
                score += title.StartsWith(t, StringComparison.Ordinal) ? 60 : title.Contains(" " + t, StringComparison.Ordinal) ? 40 : title.Contains(t, StringComparison.Ordinal) ? 25 : 5;
            }
            if (ok) scored.Add((item, score));
        }
        return [.. scored.OrderByDescending(s => s.Score).ThenBy(s => s.Item.Title, StringComparer.CurrentCultureIgnoreCase).Take(max).Select(s => s.Item)];
    }
}
