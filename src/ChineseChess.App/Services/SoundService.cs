using System.IO;
using System.Media;
using System.Windows;

namespace ChineseChess.App.Services;

/// <summary>
/// Plays two distinct local wooden piece drop sounds (crisp high-pitch for player,
/// deeper warm thud for AI) using built-in Windows SoundPlayer with zero extra dependencies.
/// </summary>
public sealed class SoundService : IDisposable
{
    private readonly byte[]? _playerWav;
    private readonly byte[]? _aiWav;
    private SoundPlayer? _activePlayer;
    private MemoryStream? _activeStream;
    private readonly object _lock = new();
    private bool _disposed;

    public bool IsEnabled { get; set; } = true;

    public SoundService()
    {
        _playerWav = LoadEmbeddedWav("Assets/Sounds/move_player.wav");
        _aiWav = LoadEmbeddedWav("Assets/Sounds/move_ai.wav");
    }

    public void PlayPlayerMove() => PlayBytes(_playerWav);

    public void PlayAiMove() => PlayBytes(_aiWav);

    private void PlayBytes(byte[]? wavBytes)
    {
        if (!IsEnabled || _disposed || wavBytes is null || wavBytes.Length == 0)
            return;

        try
        {
            lock (_lock)
            {
                if (_disposed)
                    return;

                DisposeActiveLocked();

                var stream = new MemoryStream(wavBytes, writable: false);
                var player = new SoundPlayer(stream);
                _activeStream = stream;
                _activePlayer = player;
                player.Play();
            }
        }
        catch
        {
            // Never interrupt gameplay if audio device is missing or busy
        }
    }

    private static byte[]? LoadEmbeddedWav(string relativeUri)
    {
        try
        {
            var uri = new Uri($"pack://application:,,,/ChineseChess;component/{relativeUri}", UriKind.Absolute);
            var info = Application.GetResourceStream(uri);
            if (info?.Stream is null)
                return null;

            using var stream = info.Stream;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private void DisposeActiveLocked()
    {
        try { _activePlayer?.Stop(); } catch { }
        try { _activePlayer?.Dispose(); } catch { }
        try { _activeStream?.Dispose(); } catch { }
        _activePlayer = null;
        _activeStream = null;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
            DisposeActiveLocked();
        }
    }
}
