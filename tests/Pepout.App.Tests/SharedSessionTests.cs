using System.IO;
using Pepout.Data;

namespace Pepout.App.Tests;

/// <summary>Gemeinsamer Datenordner: Anwesenheit anderer Rechner und Änderungen von außen.</summary>
[Collection("App")]
public class SharedSessionTests(AppFixture app)
{
    [Fact]
    public async Task Two_sessions_see_each_other_and_a_foreign_write_is_reported_but_an_own_save_is_not()
    {
        _ = app;   // sorgt dafür, dass die Datenbank der Test-Umgebung existiert
        using var a = new SharedSession(() => "Anna", TimeSpan.FromMilliseconds(80));
        using var b = new SharedSession(() => "Ben", TimeSpan.FromMilliseconds(80));
        var external = 0;
        a.ExternalChange += () => Interlocked.Increment(ref external);

        await AppFixture.EventuallyAsync(() => Task.FromResult(a.Others.Any(o => o.User == "Ben") && b.Others.Any(o => o.User == "Anna")));

        // eigener Speichervorgang (Datenstand steigt) gilt nicht als Änderung von außen
        DataVersion.Bump();
        File.SetLastWriteTimeUtc(DataPaths.Database, DateTime.UtcNow.AddSeconds(1));
        await Task.Delay(400);
        Assert.Equal(0, external);

        // Dateizeit steigt, ohne dass diese App gespeichert hat: ein anderer Rechner war es
        File.SetLastWriteTimeUtc(DataPaths.Database, DateTime.UtcNow.AddSeconds(5));
        await AppFixture.EventuallyAsync(() => Task.FromResult(Volatile.Read(ref external) > 0));
    }

    [Fact]
    public void Data_folder_pointer_is_resolved_in_the_documented_order()
    {
        // In den Tests steht PEPOUT_DATA; dann gilt dieser Ordner vor allem anderen und zählt als „eigener Ordner“.
        Assert.Equal(TestEnvironment.DataDir, DataPaths.AppData);
        Assert.Contains("PEPOUT", DataPaths.LocalFolder);
        Assert.Equal(DataPaths.AppData, DataPaths.SettingsFolder);
    }
}
