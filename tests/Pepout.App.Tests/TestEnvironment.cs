using System.IO;
using System.Runtime.CompilerServices;

namespace Pepout.App.Tests;

/// <summary>Legt vor dem ersten Zugriff auf die Datenpfade einen Wegwerf-Ordner fest, damit Tests nie echte Daten berühren.</summary>
internal static class TestEnvironment
{
    public static string DataDir { get; } = Path.Combine(Path.GetTempPath(), "pepout-tests-" + Guid.NewGuid().ToString("N")[..8]);

    [ModuleInitializer]
    public static void Init()
    {
        Directory.CreateDirectory(DataDir);
        Environment.SetEnvironmentVariable("PEPOUT_DATA", DataDir);
    }
}
