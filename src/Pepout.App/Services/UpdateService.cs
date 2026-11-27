using Microsoft.Extensions.Logging;
using Velopack;
using Velopack.Sources;

namespace Pepout.App.Services;

/// <summary>Selbst-Update über GitHub Releases (Velopack).</summary>
public class UpdateService(ILogger<UpdateService> log)
{
    public const string RepoUrl = "https://github.com/TrollingDEAD/PEPOUT---Personalverwaltung-und-Dienstpl-ne";

    private readonly UpdateManager _mgr = new(new GithubSource(RepoUrl, accessToken: null, prerelease: false));
    private UpdateInfo? _pending;

    public bool IsInstalled => _mgr.IsInstalled;
    public string CurrentVersion => _mgr.CurrentVersion?.ToString() ?? "Entwicklungsversion";

    /// <returns>Neue Versionsnummer oder null, wenn aktuell / nicht installiert.</returns>
    public async Task<string?> CheckAsync()
    {
        if (!_mgr.IsInstalled) return null;
        try
        {
            _pending = await _mgr.CheckForUpdatesAsync();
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
        if (_pending is null) return;
        await _mgr.DownloadUpdatesAsync(_pending);
        _mgr.ApplyUpdatesAndRestart(_pending);
    }
}
