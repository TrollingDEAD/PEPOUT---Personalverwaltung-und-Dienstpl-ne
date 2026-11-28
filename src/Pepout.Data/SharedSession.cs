using System.Text.Json;

namespace Pepout.Data;

/// <summary>Wer hat PEPOUT gerade noch auf dem gemeinsamen Datenordner geöffnet?</summary>
public record OtherSession(string User, string Machine, DateTime Started);

/// <summary>
/// Gemeinsamer Betrieb mehrerer Rechner auf einem Datenordner: jede laufende App legt eine kleine Anwesenheitsdatei ab
/// und bemerkt Änderungen, die ein anderer Rechner an der Datenbank vorgenommen hat.
/// </summary>
public sealed class SharedSession : IDisposable
{
    private static readonly TimeSpan Alive = TimeSpan.FromSeconds(75);   // 3 verpasste Herzschläge reichen nicht; erst nach gut einer Minute gilt ein Rechner als weg
    private readonly string _id = Guid.NewGuid().ToString("N")[..8];
    private readonly string _file;
    private readonly Func<string> _user;
    private readonly DateTime _started = DateTime.Now;
    private readonly Timer _timer;
    private DateTime _lastDbWrite;
    private long _lastVersion;
    private bool _disposed;

    public SharedSession(Func<string> user, TimeSpan? interval = null)
    {
        var every = interval ?? TimeSpan.FromSeconds(5);
        _user = user;
        _file = Path.Combine(DataPaths.AppData, $"session-{_id}.json");
        _lastDbWrite = DbWriteTime();
        _lastVersion = DataVersion.Current;
        Beat();
        _timer = new Timer(_ => Tick(), null, every, every);
    }

    /// <summary>Andere Rechner (oder Fenster) haben seit kurzem denselben Datenordner offen.</summary>
    public IReadOnlyList<OtherSession> Others { get; private set; } = [];

    /// <summary>Ein anderer Rechner hat die Datenbank verändert.</summary>
    public event Action? ExternalChange;

    /// <summary>Die Liste der anderen Sitzungen hat sich geändert.</summary>
    public event Action? OthersChanged;

    private static DateTime DbWriteTime()
    {
        try
        {
            var db = File.GetLastWriteTimeUtc(DataPaths.Database);
            var wal = DataPaths.Database + "-wal";
            return File.Exists(wal) && File.GetLastWriteTimeUtc(wal) > db ? File.GetLastWriteTimeUtc(wal) : db;
        }
        catch { return DateTime.MinValue; }
    }

    private void Beat()
    {
        try
        {
            File.WriteAllText(_file, JsonSerializer.Serialize(new SessionFile(_user(), Environment.MachineName, _started, DateTime.Now)));
        }
        catch { /* Ordner gerade nicht erreichbar */ }
    }

    private void Tick()
    {
        if (_disposed) return;
        Beat();

        try
        {
            var others = new List<OtherSession>();
            foreach (var f in Directory.EnumerateFiles(DataPaths.AppData, "session-*.json"))
            {
                if (f.Equals(_file, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var s = JsonSerializer.Deserialize<SessionFile>(File.ReadAllText(f));
                    if (s is null) continue;
                    if (DateTime.Now - s.Beat > Alive) { if (DateTime.Now - s.Beat > TimeSpan.FromMinutes(10)) File.Delete(f); continue; }   // verwaiste Dateien aufräumen
                    others.Add(new OtherSession(s.User, s.Machine, s.Started));
                }
                catch { /* Datei wird gerade geschrieben */ }
            }
            if (!others.Select(o => (o.User, o.Machine)).SequenceEqual(Others.Select(o => (o.User, o.Machine)))) { Others = others; OthersChanged?.Invoke(); }
        }
        catch { /* Ordner gerade nicht erreichbar */ }

        var write = DbWriteTime();
        var version = DataVersion.Current;
        if (write > _lastDbWrite)
        {
            // Eigene Speichervorgänge erhöhen den Datenstand; ein Anstieg der Dateizeit ohne eigenen Vorgang kommt von außen.
            if (version == _lastVersion) ExternalChange?.Invoke();
            _lastDbWrite = write;
        }
        _lastVersion = version;
    }

    /// <summary>Nach dem Neuladen den aktuellen Stand als bekannt annehmen.</summary>
    public void Acknowledge()
    {
        _lastDbWrite = DbWriteTime();
        _lastVersion = DataVersion.Current;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        try { File.Delete(_file); } catch { /* egal */ }
    }

    private record SessionFile(string User, string Machine, DateTime Started, DateTime Beat);
}
