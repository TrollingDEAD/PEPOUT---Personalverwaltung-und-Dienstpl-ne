using System.Text.RegularExpressions;
using System.Windows;
using Pepout.App.ViewModels;

namespace Pepout.App.Services;

/// <summary>
/// Meldet wichtige Hinweise des Cockpits (Fristen, offene Anträge, Lücken …) als Windows-Meldung, jeden Hinweis höchstens einmal pro Tag.
/// Ist der Nutzer gerade im Cockpit, bleibt es still – dort steht alles ohnehin.
/// </summary>
public class NotificationService(UiSettings ui)
{
    private TrayNotifier? _tray;

    /// <summary>Wird vom Hauptfenster gesetzt: schaut der Nutzer gerade ins Cockpit?</summary>
    public Func<bool> UserIsLooking { get; set; } = () => false;

    /// <summary>Klick auf die Meldung: Hauptfenster nach vorn holen.</summary>
    public Action? OnClick { get; set; }

    public void Attach(Window window)
    {
        _tray = new TrayNotifier(window);
        _tray.Clicked += () => OnClick?.Invoke();
    }

    /// <summary>Gleicher Hinweis, andere Zahl (z. B. „3 Anträge“ → „4 Anträge“) zählt als derselbe Hinweis.</summary>
    internal static string KeyOf(string title) => Regex.Replace(title, @"\d+", "#").Trim();

    /// <summary>Hinweise, die heute noch nicht gemeldet wurden. Aktualisiert das Merkbuch.</summary>
    internal static IReadOnlyList<ActionItem> SelectNew(IEnumerable<ActionItem> actions, Dictionary<string, string> notified, DateOnly today)
    {
        var stamp = today.ToString("yyyy-MM-dd");
        foreach (var old in notified.Where(kv => kv.Value != stamp).Select(kv => kv.Key).ToList()) notified.Remove(old);   // alte Tage aufräumen
        var fresh = new List<ActionItem>();
        foreach (var a in actions)
        {
            var key = KeyOf(a.Title);
            if (notified.ContainsKey(key)) continue;
            notified[key] = stamp;
            fresh.Add(a);
        }
        return fresh;
    }

    public void Notify(IEnumerable<ActionItem> actions)
    {
        if (!ui.Notifications || _tray is null || UserIsLooking()) return;
        var fresh = SelectNew(actions, ui.NotifiedOn, DateOnly.FromDateTime(DateTime.Today));
        if (fresh.Count == 0) return;
        ui.Save();

        var title = fresh.Count == 1 ? "PEPOUT: ein Hinweis" : $"PEPOUT: {fresh.Count} Hinweise";
        var lines = fresh.Take(3).Select(a => a.Title).ToList();
        if (fresh.Count > 3) lines.Add($"… und {fresh.Count - 3} weitere");
        _tray.Show(title, string.Join("\n", lines));
    }
}
