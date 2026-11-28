using System.IO;
using System.Text.Json;
using System.Windows.Media;
using Pepout.Data;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Pepout.App.Services;

/// <summary>Gespeicherte UI-Einstellungen (Dunkel/Hell, Akzentfarbe).</summary>
public class UiSettings
{
    public bool IsDark { get; set; } = true;
    public string Accent { get; set; } = "#4C8DFF";
    /// <summary>Zuletzt gewählte Filiale.</summary>
    public int? LastBranchId { get; set; }
    /// <summary>Der Willkommensdialog wurde schon gezeigt.</summary>
    public bool WelcomeShown { get; set; }
    public string LastSeenVersion { get; set; } = "";
    /// <summary>Ausgeblendete Bereiche im Cockpit (kpis, actions, lists, today, days, weeks).</summary>
    public List<string> HiddenCockpit { get; set; } = [];
    /// <summary>Eingeklappte Gruppen in der Seitenleiste.</summary>
    public List<string> CollapsedNav { get; set; } = [];
    /// <summary>Windows-Meldungen für Fristen, offene Anträge und Lücken.</summary>
    public bool Notifications { get; set; } = true;
    /// <summary>Schon gemeldete Hinweise: Schlüssel → Datum, damit jeder Hinweis nur einmal pro Tag erscheint.</summary>
    public Dictionary<string, string> NotifiedOn { get; set; } = [];

    private static string FilePath => Path.Combine(DataPaths.SettingsFolder, "ui-settings.json");

    public static UiSettings Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataPaths.SettingsFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch { /* Einstellungen sind nicht kritisch */ }
    }
}

/// <summary>Schaltet WPF-UI-Theme und Akzentfarbe für die ganze Anwendung um.</summary>
public static class ThemeService
{
    public static readonly IReadOnlyList<string> AccentPresets =
        ["#4C8DFF", "#8B5CF6", "#EC4899", "#EF4444", "#F97316", "#EAB308", "#22C55E", "#14B8A6"];

    public static void Apply(UiSettings s)
    {
        // Hoher Kontrast von Windows hat Vorrang vor Dunkel/Hell und Akzentfarbe.
        if (System.Windows.SystemParameters.HighContrast)
        {
            ApplicationThemeManager.Apply(ApplicationTheme.HighContrast, WindowBackdropType.None, updateAccent: false);
            return;
        }
        var theme = s.IsDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        // Erst Akzent, dann Theme (ohne Akzent-Neuberechnung), sonst bleiben manche Styles auf der alten Farbe.
        ApplicationAccentColorManager.Apply((Color)ColorConverter.ConvertFromString(s.Accent), theme);
        ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica, updateAccent: false);
    }

    /// <summary>Reagiert, wenn Windows „Hoher Kontrast“ zur Laufzeit ein- oder ausschaltet.</summary>
    public static void Watch(UiSettings s)
    {
        System.Windows.SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(System.Windows.SystemParameters.HighContrast))
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Apply(s));
        };
    }
}
