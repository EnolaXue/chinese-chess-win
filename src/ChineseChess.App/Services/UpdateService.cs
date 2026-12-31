using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace ChineseChess.App.Services;

public sealed record UpdateCheckResult(
    bool UpdateAvailable,
    string? TargetVersion,
    string? ErrorMessage = null);

/// <summary>
/// Non-blocking, offline-safe auto-updater powered by Velopack + GitHub Releases.
/// Never throws on network errors and never interrupts an active game.
/// </summary>
public sealed class UpdateService
{
    public const string DefaultRepositoryUrl = "https://github.com/EnolaXue/chinese-chess-win";

    private readonly string _repositoryUrl;
    private UpdateManager? _manager;
    private UpdateInfo? _pendingUpdate;

    public string CurrentVersion { get; }
    public bool IsInstalledViaVelopack => _manager?.IsInstalled ?? false;

    public UpdateService(string? repositoryUrl = null)
    {
        _repositoryUrl = string.IsNullOrWhiteSpace(repositoryUrl) ? DefaultRepositoryUrl : repositoryUrl;

        var ver = Assembly.GetEntryAssembly()?.GetName().Version;
        CurrentVersion = ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "1.0.0";

        try
        {
            var source = new GithubSource(_repositoryUrl, accessToken: null, prerelease: false);
            _manager = new UpdateManager(source);
            if (_manager.CurrentVersion is not null)
                CurrentVersion = _manager.CurrentVersion.ToString();
        }
        catch
        {
            // Running unpackaged (e.g., dev/portable mode) — stay offline-safe
            _manager = null;
        }
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        if (_manager is null || !_manager.IsInstalled)
        {
            return new UpdateCheckResult(false, null, "当前为便携/开发版本，未启用自动更新。");
        }

        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            UpdateInfo? info = await Task.Run(() => _manager.CheckForUpdatesAsync(), linked.Token)
                .ConfigureAwait(false);

            if (info is null)
            {
                _pendingUpdate = null;
                return new UpdateCheckResult(false, null);
            }

            _pendingUpdate = info;
            return new UpdateCheckResult(true, info.TargetFullRelease.Version.ToString());
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, null, $"检查更新失败（可继续离线游玩）：{ex.Message}");
        }
    }

    public async Task<(bool Success, string? ErrorMessage)> DownloadAndApplyAsync(
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (_manager is null || _pendingUpdate is null)
            return (false, "当前没有可用的更新包。");

        try
        {
            await _manager.DownloadUpdatesAsync(
                _pendingUpdate,
                p => progress?.Report(p),
                cancellationToken).ConfigureAwait(false);

            // Velopack verifies package integrity (SHA-1/SHA-256) before applying
            _manager.ApplyUpdatesAndRestart(_pendingUpdate);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"更新下载或安装失败（现有版本不受影响）：{ex.Message}");
        }
    }
}
