namespace ChineseChess.Core.Models;

public enum GameOutcome
{
    InProgress = 0,
    RedWin = 1,
    BlackWin = 2,
    Draw = 3
}

public enum GameEndReason
{
    None = 0,
    Checkmate = 1,
    Stalemate = 2,
    SixtyMoveRule = 3,
    RepetitionDraw = 4
}
