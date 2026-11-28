using System.IO;
using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pepout.App.Services;
using Pepout.Data;

namespace Pepout.App.Tests;

/// <summary>Datenbank-Gesundheit und Diagnose-Paket.</summary>
[Collection("App")]
public class HealthTests(AppFixture app)
{
    [Fact]
    public async Task A_healthy_database_passes_and_a_damaged_copy_is_detected()
    {
        _ = app;
        var good = await DbHealth.CheckAsync(full: true);
        Assert.True(good.Ok, good.Message);
        Assert.True(good.SizeBytes > 0);

        // Kopie anlegen und mitten in der Datei Müll schreiben
        var copy = Path.Combine(TestEnvironment.DataDir, "kaputt.db");
        SqliteConnection.ClearAllPools();
        await using (var src = new SqliteConnection($"Data Source={DataPaths.Database};Pooling=False"))
        await using (var dst = new SqliteConnection($"Data Source={copy};Pooling=False"))
        {
            await src.OpenAsync(); await dst.OpenAsync();
            src.BackupDatabase(dst);
        }
        SqliteConnection.ClearAllPools();
        var bytes = await File.ReadAllBytesAsync(copy);
        for (var i = 4096 * 2; i < Math.Min(bytes.Length, 4096 * 6); i++) bytes[i] = 0xAB;
        await File.WriteAllBytesAsync(copy, bytes);

        var bad = false;
        try { bad = !(await DbHealth.CheckAsync(copy, full: true)).Ok; }
        catch (SqliteException) { bad = true; }   // so stark beschädigt, dass schon das Öffnen scheitert
        Assert.True(bad);
    }

    [Fact]
    public async Task Diagnostics_package_contains_counts_and_version_but_no_personal_data()
    {
        var factory = app.Get<IDbContextFactory<PepoutDbContext>>();
        var path = await DiagnosticsPackage.CreateAsync(TestEnvironment.DataDir, factory, "Test 1.2.3");

        using var zip = ZipFile.OpenRead(path);
        var info = await new StreamReader(zip.GetEntry("info.txt")!.Open()).ReadToEndAsync();
        Assert.Contains("PEPOUT Test 1.2.3", info);
        Assert.Contains("Mitarbeiter 6", info);              // Zähler statt Namen
        Assert.DoesNotContain("Anders", info);
        Assert.DoesNotContain("Berger", info);
        Assert.NotNull(zip.GetEntry("LIESMICH.txt"));
    }
}
