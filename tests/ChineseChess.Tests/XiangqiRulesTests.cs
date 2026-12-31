using ChineseChess.Core.Models;
using ChineseChess.Core.Rules;
using Xunit;

namespace ChineseChess.Tests;

public class XiangqiRulesTests
{
    [Fact]
    public void StartPosition_Has44LegalMovesForRed_AndMatchesStandardFen()
    {
        var board = new XiangqiBoard();
        Assert.Equal(XiangqiBoard.StandardStartFen, board.ToFen());
        var moves = board.GetAllLegalMoves();
        Assert.Equal(44, moves.Count);
    }

    [Fact]
    public void HorseLeg_BlocksJumpWhenOccupied()
    {
        var board = new XiangqiBoard();
        // Put Black king on col 3 so kings are not facing; blocking piece at (8,1) right in front of Red horse at (9,1)
        board.LoadFen("3k5/9/9/9/9/9/9/9/1P7/1N2K4 w - - 0 1");
        var moves = board.GetLegalMovesForPiece(new Position(9, 1));
        // Forward jumps (-2,-1) and (-2,+1) are blocked; only right jump (8,3) is legal
        Assert.Single(moves);
        Assert.Equal(new Position(8, 3), moves[0].To);
    }

    [Fact]
    public void ElephantEye_AndRiver_AreEnforced()
    {
        var board = new XiangqiBoard();
        // Red elephant at (5,2) cannot cross river to row 3; eye at (6,3) blocked by pawn
        board.LoadFen("3k5/9/9/9/9/2B6/3P5/9/9/4K4 w - - 0 1");
        var moves = board.GetLegalMovesForPiece(new Position(5, 2));
        // Only (7,0) is legal
        Assert.Single(moves);
        Assert.Equal(new Position(7, 0), moves[0].To);
    }

    [Fact]
    public void Cannon_CapturesOnlyByJumpingExactlyOnePiece()
    {
        var board = new XiangqiBoard();
        // Red cannon at (7,1), screen pawn at (5,1), black chariot at (2,1), black horse at (0,1)
        board.LoadFen("1n1k5/9/1r7/9/9/1P7/9/1C7/9/4K4 w - - 0 1");
        var moves = board.GetLegalMovesForPiece(new Position(7, 1));
        Assert.Contains(moves, m => m.To == new Position(2, 1)); // Can capture black chariot
        Assert.DoesNotContain(moves, m => m.To == new Position(5, 1)); // Cannot capture own pawn
        Assert.DoesNotContain(moves, m => m.To == new Position(0, 1)); // Cannot jump two pieces
    }

    [Fact]
    public void FlyingGeneral_PreventsExposingKingsOnSameFile()
    {
        var board = new XiangqiBoard();
        // Black king at (0,4), Red chariot at (5,4), Red king at (9,4)
        board.LoadFen("4k4/9/9/9/9/4R4/9/9/9/4K4 w - - 0 1");
        var chariotMoves = board.GetLegalMovesForPiece(new Position(5, 4));
        // Chariot cannot leave col 4 or kings would face each other
        Assert.All(chariotMoves, m => Assert.Equal(4, m.To.Col));
    }

    [Fact]
    public void Soldier_CannotMoveSidewaysBeforeRiver_CanAfterRiver()
    {
        var board = new XiangqiBoard();
        // Red soldier at (6,4) (before river) and (4,2) (crossed river)
        board.LoadFen("4k4/9/9/9/2P6/9/4P4/9/9/4K4 w - - 0 1");

        var beforeRiver = board.GetLegalMovesForPiece(new Position(6, 4));
        Assert.Single(beforeRiver);
        Assert.Equal(new Position(5, 4), beforeRiver[0].To);

        var afterRiver = board.GetLegalMovesForPiece(new Position(4, 2));
        Assert.Equal(3, afterRiver.Count);
        Assert.Contains(afterRiver, m => m.To == new Position(3, 2));
        Assert.Contains(afterRiver, m => m.To == new Position(4, 1));
        Assert.Contains(afterRiver, m => m.To == new Position(4, 3));
    }

    [Fact]
    public void Checkmate_EndsGameWithWinner()
    {
        var session = new GameSession();
        // Black king at (0,3), Red king at (9,4), Red rook at (1,0) covers row 1, Red rook at (2,1) moves to (0,1) -> checkmate!
        session.Restore(
            new GameSettings(),
            "3k5/R8/1R7/9/9/9/9/9/9/4K4 w - - 0 1",
            []);

        Assert.True(session.TryMakeMove(new Position(2, 1), new Position(0, 1), out _));
        Assert.True(session.IsGameOver);
        Assert.Equal(GameOutcome.RedWin, session.Outcome);
        Assert.Equal(GameEndReason.Checkmate, session.EndReason);
    }

    [Fact]
    public void ThreefoldRepetition_EndsInDraw()
    {
        var session = new GameSession();
        session.Restore(new GameSettings(), "3k5/9/9/9/9/9/9/9/R8/4K4 w - - 0 1", []);

        // Repeat position 3 times
        for (int i = 0; i < 2; i++)
        {
            Assert.True(session.TryMakeMove(new Position(8, 0), new Position(8, 1), out _));
            Assert.True(session.TryMakeMove(new Position(0, 3), new Position(1, 3), out _));
            Assert.True(session.TryMakeMove(new Position(8, 1), new Position(8, 0), out _));
            Assert.True(session.TryMakeMove(new Position(1, 3), new Position(0, 3), out _));
        }

        Assert.True(session.IsGameOver);
        Assert.Equal(GameOutcome.Draw, session.Outcome);
        Assert.Equal(GameEndReason.RepetitionDraw, session.EndReason);
    }

    [Fact]
    public void Stalemate_IsLossForSideWithNoLegalMoves()
    {
        var session = new GameSession();
        // Black king at (0,3), NOT in check, Red king at (9,4), Red pawn at (1,3) -> wait, pawn at (1,3) checks!
        // Instead: Black king at (0,3) cannot go to (0,4) (facing Red king at 9,4) and cannot go to (1,3) (covered by Red rook at 1,8)
        session.Restore(
            new GameSettings(),
            "3k5/8R/9/9/9/9/9/9/9/4K4 b - - 0 1",
            []);

        // Wait: Restore evaluates end condition only on moves, so let's reach stalemate by moving Red rook from (2,8) to (1,8)!
        session.Restore(
            new GameSettings(),
            "3k5/9/8R/9/9/9/9/9/9/4K4 w - - 0 1",
            []);

        Assert.True(session.TryMakeMove(new Position(2, 8), new Position(1, 8), out _));
        Assert.True(session.IsGameOver);
        Assert.Equal(GameOutcome.RedWin, session.Outcome);
        Assert.Equal(GameEndReason.Stalemate, session.EndReason);
    }

    [Fact]
    public void ChineseNotation_FormatsClassicOpeningsCorrectly()
    {
        var session = new GameSession();
        // 炮二平五: Red cannon at (7,7) -> (7,4)
        Assert.True(session.TryMakeMove(new Position(7, 7), new Position(7, 4), out Move? m1));
        Assert.Equal("炮二平五", m1!.ChineseNotation);

        // 马8进7: Black horse at (0,7) -> (2,6)
        Assert.True(session.TryMakeMove(new Position(0, 7), new Position(2, 6), out Move? m2));
        Assert.Equal("马８进７", m2!.ChineseNotation);
    }
}
