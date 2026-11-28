using System.Text.Json;

namespace Pepout.Data;

public static class DataPaths
{
    /// <summary>Immer lokaler Ordner: hier liegt nur die Verweisdatei auf einen anderen Datenordner.</summary>
    public static string LocalFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PEPOUT");

    private static string PointerFile => Path.Combine(LocalFolder, "location.json");

    /// <summary>
    /// Nutzerdaten liegen außerhalb des App-Ordners, damit Updates sie nie überschreiben.
    /// Reihenfolge: Umgebungsvariable <c>PEPOUT_DATA</c> (Tests, portabler Betrieb), dann der in den Einstellungen gewählte Ordner
    /// (z. B. ein gemeinsames Netzlaufwerk), sonst %AppData%\PEPOUT.
    /// </summary>
    public static string AppData { get; } = Resolve();

    /// <summary>Daten liegen in einem anderen als dem lokalen Standardordner (z. B. Netzlaufwerk).</summary>
    public static bool IsCustomFolder => !string.Equals(Path.GetFullPath(AppData), Path.GetFullPath(LocalFolder), StringComparison.OrdinalIgnoreCase);

    /// <summary>Darstellung (Design, Akzentfarbe) gilt pro Rechner, auch wenn die Daten gemeinsam liegen.</summary>
    public static string SettingsFolder => Environment.GetEnvironmentVariable("PEPOUT_DATA") is { Length: > 0 } custom ? custom : LocalFolder;

    public static string Database => Path.Combine(AppData, "pepout.db");
    public static string Backups => Path.Combine(AppData, "backups");
    public static string Logs => Path.Combine(LocalFolder, "logs");   // Protokolle bleiben pro Rechner

    /// <summary>SQLite-Verbindung; wartet bei gleichzeitigem Zugriff mehrerer Rechner bis zu 20 Sekunden auf die Sperre.</summary>
    public static string ConnectionString => $"Data Source={Database};Default Timeout=20";

    private static string Resolve()
    {
        if (Environment.GetEnvironmentVariable("PEPOUT_DATA") is { Length: > 0 } custom) return custom;
        try
        {
            if (File.Exists(PointerFile) && JsonSerializer.Deserialize<Pointer>(File.ReadAllText(PointerFile)) is { Folder: { Length: > 0 } folder } && Directory.Exists(folder))
                return folder;
        }
        catch { /* beschädigte Verweisdatei: lokalen Ordner nehmen */ }
        return LocalFolder;
    }

    /// <summary>Merkt sich einen anderen Datenordner für den nächsten Start (null = zurück zum lokalen Ordner).</summary>
    public static void SetFolder(string? folder)
    {
        Directory.CreateDirectory(LocalFolder);
        if (string.IsNullOrWhiteSpace(folder)) { if (File.Exists(PointerFile)) File.Delete(PointerFile); return; }
        File.WriteAllText(PointerFile, JsonSerializer.Serialize(new Pointer(folder)));
    }

    private record Pointer(string Folder);
}
