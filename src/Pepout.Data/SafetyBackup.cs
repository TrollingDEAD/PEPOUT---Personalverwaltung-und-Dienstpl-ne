using Microsoft.Data.Sqlite;

namespace Pepout.Data;

/// <summary>Sicherheitskopie vor riskanten Aktionen (Import, Filiale löschen …). Gibt den Pfad zurück oder null, falls es nicht ging.</summary>
public static class SafetyBackup
{
    public static string? Create(string reason)
    {
        try
        {
            Directory.CreateDirectory(DataPaths.Backups);
            var target = Path.Combine(DataPaths.Backups, $"vor-{reason}-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            using var src = new SqliteConnection($"Data Source={DataPaths.Database};Pooling=False");
            using var dst = new SqliteConnection($"Data Source={target};Pooling=False");
            src.Open(); dst.Open();
            src.BackupDatabase(dst);
            // Nur die letzten 10 automatischen Sicherungen dieser Art behalten
            foreach (var old in Directory.GetFiles(DataPaths.Backups, $"vor-{reason}-*.db").OrderDescending().Skip(10)) File.Delete(old);
            return target;
        }
        catch { return null; }
    }
}
