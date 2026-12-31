using ChineseChess.Core.Models;

namespace ChineseChess.Core.Engine;

public interface IXiangqiEngine : IAsyncDisposable, IDisposable
{
    bool IsRunning { get; }
    string EngineName { get; }
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<string?> GetBestMoveAsync(string fen, Difficulty difficulty, CancellationToken cancellationToken = default);
}
