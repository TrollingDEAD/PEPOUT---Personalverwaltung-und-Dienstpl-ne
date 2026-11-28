using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Pepout.Data;

namespace Pepout.App.Services;

/// <summary>Packt Version, Systemdaten, Datenbankzustand (nur Zähler, keine Namen) und die letzten Protokolldateien für eine Fehlersuche zusammen.</summary>
public static class DiagnosticsPackage
{
    public static async Task<string> CreateAsync(string folder, IDbContextFactory<PepoutDbContext> factory, string version)
    {
        var path = Path.Combine(folder, $"PEPOUT-Diagnose-{DateTime.Now:yyyyMMdd-HHmm}.zip");
        var health = await DbHealth.CheckAsync(full: true);

        var info = new StringBuilder();
        info.AppendLine($"PEPOUT {version}");
        info.AppendLine($"Erstellt: {DateTime.Now:dd.MM.yyyy HH:mm}");
        info.AppendLine($"System: {Environment.OSVersion} · .NET {Environment.Version} · {(Environment.Is64BitOperatingSystem ? "64" : "32")} Bit");
        info.AppendLine($"Datenordner: {(DataPaths.IsCustomFolder ? "gemeinsamer/anderer Ordner" : "lokal")}");
        info.AppendLine($"Datenbank: {health.Message} · Größe {health.SizeBytes / 1024.0 / 1024:0.0} MB · ungenutzt {health.ReclaimableBytes / 1024.0 / 1024:0.0} MB · frei auf Laufwerk {(health.FreeDiskBytes < 0 ? "unbekannt" : $"{health.FreeDiskBytes / 1024.0 / 1024 / 1024:0.0} GB")}");

        await using (var db = await factory.CreateDbContextAsync())
        {
            info.AppendLine();
            info.AppendLine("Anzahl Datensätze (ohne Inhalte):");
            info.AppendLine($"  Filialen {await db.Branches.CountAsync()} · Mitarbeiter {await db.Employees.CountAsync()} · Dienste {await db.Assignments.CountAsync()}");
            info.AppendLine($"  Zeitbuchungen {await db.TimeBookings.CountAsync()} · Urlaubsanträge {await db.VacationRequests.CountAsync()} · Veröffentlichungen {await db.Publications.CountAsync()}");
            info.AppendLine($"  Protokolleinträge {await db.AuditLog.CountAsync()} · Benutzerkonten {await db.Users.CountAsync()}");
            var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToList();
            info.AppendLine($"  Datenbankstand: {migrations.LastOrDefault() ?? "unbekannt"}");
        }

        await using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        void Text(string name, string content)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            w.Write(content);
        }
        Text("info.txt", info.ToString());
        Text("LIESMICH.txt", "Dieses Paket enthält keine Namen, Pläne oder Krankheitsdaten – nur Version, Systemdaten, Zähler und Protokolldateien der App.\r\nProtokolle können Fehlermeldungen enthalten; bei Bedarf vor dem Weitergeben ansehen.");

        if (Directory.Exists(DataPaths.Logs))
            foreach (var log in new DirectoryInfo(DataPaths.Logs).GetFiles("pepout-*.log").OrderByDescending(f => f.LastWriteTime).Take(3))
            {
                try
                {
                    await using var src = new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    await using var dst = zip.CreateEntry("logs/" + log.Name).Open();
                    await src.CopyToAsync(dst);
                }
                catch { /* Datei gerade gesperrt */ }
            }
        return path;
    }

    public static void Reveal(string file)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true }); }
        catch { /* Explorer nicht verfügbar */ }
    }
}
