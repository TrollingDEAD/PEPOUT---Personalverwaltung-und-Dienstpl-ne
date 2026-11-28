using Microsoft.Data.Sqlite;

namespace Pepout.Data;

public record DbHealthReport(bool Ok, string Message, long SizeBytes, long FreeBytes, long ReclaimableBytes, long FreeDiskBytes);

/// <summary>Zustand der Datenbankdatei: Integrität, Größe, ungenutzter Platz und freier Speicher auf dem Laufwerk.</summary>
public static class DbHealth
{
    public static async Task<DbHealthReport> CheckAsync(string? path = null, bool full = false)
    {
        path ??= DataPaths.Database;
        if (!File.Exists(path)) return new DbHealthReport(true, "Noch keine Datenbank vorhanden.", 0, 0, 0, FreeDisk(path));

        await using var c = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False;Default Timeout=20");
        await c.OpenAsync();
        string result;
        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = full ? "PRAGMA integrity_check;" : "PRAGMA quick_check;";
            var rows = new List<string>();
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync() && rows.Count < 5) rows.Add(r.GetString(0));
            result = string.Join("; ", rows);
        }
        var pages = await Scalar(c, "PRAGMA page_count;");
        var size = await Scalar(c, "PRAGMA page_size;");
        var free = await Scalar(c, "PRAGMA freelist_count;");
        var ok = result.Equals("ok", StringComparison.OrdinalIgnoreCase);
        return new DbHealthReport(ok, ok ? "Datenbank in Ordnung." : "Die Datenbank meldet Fehler: " + result, pages * size, free * size, free * size, FreeDisk(path));
    }

    private static async Task<long> Scalar(SqliteConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0);
    }

    private static long FreeDisk(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace; }
        catch { return -1; }   // Netzpfade ohne Laufwerksbuchstaben
    }

    /// <summary>Gibt ungenutzten Platz in der Datei frei. Sollte nur laufen, wenn sonst niemand die Datenbank offen hat.</summary>
    public static async Task VacuumAsync(string? path = null)
    {
        path ??= DataPaths.Database;
        SqliteConnection.ClearAllPools();
        await using var c = new SqliteConnection($"Data Source={path};Pooling=False;Default Timeout=30");
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "VACUUM;";
        await cmd.ExecuteNonQueryAsync();
    }
}
