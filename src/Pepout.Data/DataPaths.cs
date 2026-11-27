namespace Pepout.Data;

public static class DataPaths
{
    /// <summary>
    /// Nutzerdaten liegen außerhalb des App-Ordners, damit Updates sie nie überschreiben.
    /// Mit der Umgebungsvariable <c>PEPOUT_DATA</c> lässt sich ein anderer Ordner wählen (Tests, portabler Betrieb).
    /// </summary>
    public static string AppData { get; } = Environment.GetEnvironmentVariable("PEPOUT_DATA") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PEPOUT");

    public static string Database => Path.Combine(AppData, "pepout.db");
    public static string Backups => Path.Combine(AppData, "backups");
    public static string Logs => Path.Combine(AppData, "logs");
}
