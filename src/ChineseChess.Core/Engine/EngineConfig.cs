using ChineseChess.Core.Models;

namespace ChineseChess.Core.Engine;

public sealed record DifficultyProfile(
    int SkillLevel,
    int MaxDepth,
    int MoveTimeMs,
    int Threads,
    int HashMb);

public static class EngineConfig
{
    public const string ReleaseTag = "xiangqi-c07e94a5c7cb";
    public const string UpstreamAssetName = "fairy-stockfish_x86-64-modern.exe";
    public const string LocalFileName = "fairy-stockfish-xiangqi.exe";
    public const string ExpectedSha256 = "31CD2E7460E5D19F9514840E92645EBD13D44A9B9A8A773B6B8860584782DFCF";

    public static DifficultyProfile GetProfile(Difficulty difficulty) => difficulty switch
    {
        Difficulty.Beginner => new DifficultyProfile(
            SkillLevel: -5,
            MaxDepth: 4,
            MoveTimeMs: 400,
            Threads: 1,
            HashMb: 16),
        Difficulty.Normal => new DifficultyProfile(
            SkillLevel: 3,
            MaxDepth: 8,
            MoveTimeMs: 800,
            Threads: 1,
            HashMb: 32),
        Difficulty.Advanced => new DifficultyProfile(
            SkillLevel: 12,
            MaxDepth: 12,
            MoveTimeMs: 1500,
            Threads: 2,
            HashMb: 32),
        _ => new DifficultyProfile(3, 8, 800, 1, 32)
    };
}
