using Microsoft.Extensions.Logging;
using Velopack;
using Velopack.Sources;

namespace Pepout.App.Services;

/// <summary>Selbst-Update über GitHub Releases (Velopack).</summary>
public class UpdateService(ILogger<UpdateService> log)
{
    public const string RepoUrl = "https://github.com/TrollingDEAD/PEPOUT---Personalverwaltung-und-Dienstpl-ne";

    // Der Update-Manager entsteht erst bei Bedarf; ohne Velopack-Installation (Entwicklung, Tests) gibt es ihn nicht.
    private readonly Lazy<UpdateManager?> _lazy = new(() =>
    {
        try { return new UpdateManager(new GithubSource(RepoUrl, accessToken: null, prerelease: false)); }
        catch { return null; }
    });
    private UpdateManager? Manager => _lazy.Value;
    private UpdateInfo? _pending;

    /// <summary>Was ist neu? Hinweistext des gefundenen Updates (Markdown aus den Release-Notizen), sonst leer.</summary>
    public string PendingNotes => _pending?.TargetFullRelease.NotesMarkdown?.Trim() ?? "";

    public bool IsInstalled => Manager?.IsInstalled == true;
    public string CurrentVersion => Manager?.CurrentVersion?.ToString() ?? "Entwicklungsversion";

    /// <returns>Neue Versionsnummer oder null, wenn aktuell / nicht installiert.</returns>
    public async Task<string?> CheckAsync()
    {
        if (Manager is not { IsInstalled: true } mgr) return null;
        try
        {
            _pending = await mgr.CheckForUpdatesAsync();
            return _pending?.TargetFullRelease.Version.ToString();
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Update-Prüfung fehlgeschlagen");
            return null;
        }
    }

    public async Task DownloadAndRestartAsync()
    {
        if (_pending is null || Manager is not { } mgr) return;
        await mgr.DownloadUpdatesAsync(_pending);
        mgr.ApplyUpdatesAndRestart(_pending);
    }
}
