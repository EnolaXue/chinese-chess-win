using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace ChineseChess.App.Services;

public enum UpdateStatusKind
{
    Idle,
    Checking,
    UpToDate,
    UpdateAvailable,
    Downloading,
    WaitingForRestart,
    Updated,
    CheckFailed,
    UpdateFailed,
    Portable,
    Disabled
}

public sealed record UpdateCheckResult(
    bool UpdateAvailable,
    string? TargetVersion,
    bool Failed = false,
    bool IsPortable = false,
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
        CurrentVersion = ResolveRuntimeVersion();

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

    public static string ResolveRuntimeVersion(Assembly? assembly = null)
    {
        Assembly? target = assembly ?? Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        if (target is null)
            return "未知";

        string? infoVer = target.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            string cleaned = plusIdx >= 0 ? infoVer[..plusIdx] : infoVer;
            cleaned = cleaned.Trim();
            if (!string.IsNullOrEmpty(cleaned))
                return cleaned;
        }

        Version? asmVer = target.GetName().Version;
        if (asmVer is not null)
            return asmVer.Build >= 0 ? $"{asmVer.Major}.{asmVer.Minor}.{asmVer.Build}" : asmVer.ToString();

        return "未知";
    }

    public static string FormatStatusText(
        UpdateStatusKind status,
        string? targetVersion = null,
        int? progressPercent = null) => status switch
        {
            UpdateStatusKind.Checking => "检查更新中...",
            UpdateStatusKind.UpToDate => "已是最新",
            UpdateStatusKind.UpdateAvailable => string.IsNullOrWhiteSpace(targetVersion)
                ? "发现新版本"
                : $"发现 v{targetVersion}",
            UpdateStatusKind.Downloading => progressPercent is >= 0
                ? $"下载中 {Math.Clamp(progressPercent.Value, 0, 100)}%"
                : "下载中...",
            UpdateStatusKind.WaitingForRestart => "等待重启...",
            UpdateStatusKind.Updated => "更新完成",
            UpdateStatusKind.CheckFailed => "检查失败",
            UpdateStatusKind.UpdateFailed => "更新失败",
            UpdateStatusKind.Portable => "便携版",
            UpdateStatusKind.Disabled => "已关闭检查",
            _ => string.Empty
        };

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        if (_manager is null || !_manager.IsInstalled)
        {
            return new UpdateCheckResult(false, null, Failed: false, IsPortable: true, "当前为便携/开发版本，未启用自动更新。");
        }

        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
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
            return new UpdateCheckResult(false, null, Failed: true, IsPortable: false, $"检查更新失败（可继续离线游玩）：{ex.Message}");
        }
    }

    public async Task<(bool Success, string? ErrorMessage)> DownloadAndApplyAsync(
        IProgress<int>? progress = null,
        Action? onReadyToRestart = null,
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

            onReadyToRestart?.Invoke();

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
