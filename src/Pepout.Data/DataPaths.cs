namespace Pepout.Data;

public static class DataPaths
{
    /// <summary>Nutzerdaten liegen außerhalb des App-Ordners, damit Updates sie nie überschreiben.</summary>
    public static string AppData { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PEPOUT");

    public static string Database => Path.Combine(AppData, "pepout.db");
    public static string Backups => Path.Combine(AppData, "backups");
    public static string Logs => Path.Combine(AppData, "logs");
}
