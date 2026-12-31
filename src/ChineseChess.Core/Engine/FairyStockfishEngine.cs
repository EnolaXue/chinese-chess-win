using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ChineseChess.Core.Models;

namespace ChineseChess.Core.Engine;

public sealed class FairyStockfishEngine : IXiangqiEngine
{
    private readonly string _enginePath;
    private readonly string? _expectedSha256;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private Process? _process;
    private StreamWriter? _stdin;
    private StreamReader? _stdout;
    private WindowsJobObject? _jobObject;
    private Difficulty? _appliedDifficulty;
    private bool _disposed;

    public bool IsRunning => _process is { HasExited: false };
    public string EngineName { get; private set; } = "Fairy-Stockfish";
    public int? ProcessId => IsRunning ? _process?.Id : null;

    public FairyStockfishEngine(string enginePath, string? expectedSha256 = EngineConfig.ExpectedSha256)
    {
        _enginePath = enginePath;
        _expectedSha256 = expectedSha256;
    }

    public static bool VerifyEngineFile(string enginePath, string expectedSha256, out string actualSha256)
    {
        actualSha256 = "";
        if (!File.Exists(enginePath))
            return false;

        using FileStream fs = File.OpenRead(enginePath);
        byte[] hash = SHA256.HashData(fs);
        actualSha256 = Convert.ToHexString(hash);
        return string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsRunning)
                return;

            await StartProcessLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string?> GetBestMoveAsync(string fen, Difficulty difficulty, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsRunning)
                await StartProcessLockedAsync(cancellationToken).ConfigureAwait(false);

            await ApplyDifficultyLockedAsync(difficulty, cancellationToken).ConfigureAwait(false);

            DifficultyProfile profile = EngineConfig.GetProfile(difficulty);
            await SendLineLockedAsync($"position fen {fen}").ConfigureAwait(false);
            await SendLineLockedAsync($"go depth {profile.MaxDepth} movetime {profile.MoveTimeMs}").ConfigureAwait(false);

            // Hard timeout safety margin so UI can never hang forever
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(profile.MoveTimeMs + 10_000));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            try
            {
                while (true)
                {
                    string? line = await ReadLineWithCancellationAsync(linkedCts.Token).ConfigureAwait(false);
                    if (line is null)
                    {
                        // Process exited unexpectedly
                        StopProcessLocked();
                        return null;
                    }

                    if (line.StartsWith("bestmove ", StringComparison.Ordinal))
                    {
                        string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2 && !string.Equals(parts[1], "(none)", StringComparison.OrdinalIgnoreCase))
                            return parts[1];
                        return null;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Tell engine to stop searching and drain until bestmove so it remains reusable
                await TryStopSearchLockedAsync().ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested)
                    throw;
                return null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StartProcessLockedAsync(CancellationToken cancellationToken)
    {
        StopProcessLocked();

        if (!File.Exists(_enginePath))
            throw new FileNotFoundException($"找不到象棋引擎文件：{_enginePath}", _enginePath);

        if (!string.IsNullOrWhiteSpace(_expectedSha256))
        {
            if (!VerifyEngineFile(_enginePath, _expectedSha256, out string actual))
            {
                throw new InvalidDataException(
                    $"象棋引擎文件完整性校验失败。\n期望 SHA-256: {_expectedSha256}\n实际 SHA-256: {actual}");
            }
        }

        var psi = new ProcessStartInfo
        {
            FileName = _enginePath,
            WorkingDirectory = Path.GetDirectoryName(_enginePath) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8
        };

        var process = new Process { StartInfo = psi };
        if (!process.Start())
            throw new InvalidOperationException("无法启动 Fairy-Stockfish 引擎进程。");

        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch
        {
            // Non-fatal if OS restricts priority adjustment
        }

        _jobObject = new WindowsJobObject();
        _jobObject.AssignProcess(process);

        _process = process;
        _stdin = process.StandardInput;
        _stdout = process.StandardOutput;
        _appliedDifficulty = null;

        // Drain stderr asynchronously so buffer never blocks
        _ = Task.Run(async () =>
        {
            try
            {
                while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is not null) { }
            }
            catch { }
        });

        await SendLineLockedAsync("uci").ConfigureAwait(false);
        using var initTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, initTimeout.Token);

        while (true)
        {
            string? line = await ReadLineWithCancellationAsync(linked.Token).ConfigureAwait(false);
            if (line is null)
                throw new InvalidOperationException("象棋引擎初始化失败：进程提前退出。");

            if (line.StartsWith("id name ", StringComparison.Ordinal))
                EngineName = line["id name ".Length..].Trim();

            if (line == "uciok")
                break;
        }

        await SendLineLockedAsync("setoption name UCI_Variant value xiangqi").ConfigureAwait(false);
        await SendLineLockedAsync("setoption name Move Overhead value 30").ConfigureAwait(false);
        await WaitForReadyLockedAsync(linked.Token).ConfigureAwait(false);
    }

    private async Task ApplyDifficultyLockedAsync(Difficulty difficulty, CancellationToken cancellationToken)
    {
        if (_appliedDifficulty == difficulty)
            return;

        DifficultyProfile profile = EngineConfig.GetProfile(difficulty);
        await SendLineLockedAsync($"setoption name Threads value {profile.Threads}").ConfigureAwait(false);
        await SendLineLockedAsync($"setoption name Hash value {profile.HashMb}").ConfigureAwait(false);
        await SendLineLockedAsync($"setoption name Skill Level value {profile.SkillLevel}").ConfigureAwait(false);
        await WaitForReadyLockedAsync(cancellationToken).ConfigureAwait(false);
        _appliedDifficulty = difficulty;
    }

    private async Task WaitForReadyLockedAsync(CancellationToken cancellationToken)
    {
        await SendLineLockedAsync("isready").ConfigureAwait(false);
        while (true)
        {
            string? line = await ReadLineWithCancellationAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
                throw new InvalidOperationException("象棋引擎无响应。");
            if (line == "readyok")
                return;
        }
    }

    private async Task TryStopSearchLockedAsync()
    {
        if (!IsRunning)
            return;

        try
        {
            await SendLineLockedAsync("stop").ConfigureAwait(false);
            using var drainCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800));
            while (true)
            {
                string? line = await ReadLineWithCancellationAsync(drainCts.Token).ConfigureAwait(false);
                if (line is null || line.StartsWith("bestmove ", StringComparison.Ordinal))
                    break;
            }
        }
        catch
        {
            // If engine didn't respond to stop cleanly, recycle it on next call
            StopProcessLocked();
        }
    }

    private async Task SendLineLockedAsync(string command)
    {
        if (_stdin is null)
            throw new InvalidOperationException("引擎未启动。");
        await _stdin.WriteLineAsync(command).ConfigureAwait(false);
        await _stdin.FlushAsync().ConfigureAwait(false);
    }

    private async Task<string?> ReadLineWithCancellationAsync(CancellationToken cancellationToken)
    {
        if (_stdout is null)
            return null;
        return await _stdout.ReadLineAsync(cancellationToken).ConfigureAwait(false);
    }

    private void StopProcessLocked()
    {
        Process? proc = _process;
        _process = null;
        _stdin = null;
        _stdout = null;
        _appliedDifficulty = null;

        if (proc is not null)
        {
            try
            {
                if (!proc.HasExited)
                {
                    try
                    {
                        proc.StandardInput.WriteLine("stop");
                        proc.StandardInput.WriteLine("quit");
                        proc.StandardInput.Flush();
                    }
                    catch { }

                    if (!proc.WaitForExit(1500))
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(1500);
                    }
                }
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
        }

        _jobObject?.Dispose();
        _jobObject = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopProcessLocked();
        _gate.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
