namespace ChineseChess.Core.Models;

public enum Difficulty
{
    Beginner = 0,
    Normal = 1,
    Advanced = 2
}

public static class DifficultyExtensions
{
    public static string ToChineseName(this Difficulty difficulty) => difficulty switch
    {
        Difficulty.Beginner => "初级",
        Difficulty.Normal => "普通",
        Difficulty.Advanced => "进阶",
        _ => "普通"
    };
}

public sealed record GameSettings(
    PieceColor PlayerSide = PieceColor.Red,
    PieceColor FirstMover = PieceColor.Red,
    Difficulty Difficulty = Difficulty.Normal);
