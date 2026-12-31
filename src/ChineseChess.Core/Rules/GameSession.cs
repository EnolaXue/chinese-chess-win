using ChineseChess.Core.Models;

namespace ChineseChess.Core.Rules;

public sealed record MoveRecord(
    int PlyIndex,
    Move Move,
    string FenAfterMove,
    string PositionKeyAfterMove,
    bool CausedCheck);

public sealed class GameSession
{
    public const int SixtyMoveHalfMoveLimit = 120;

    private readonly List<MoveRecord> _history = [];
    private string _initialFen = XiangqiBoard.StandardStartFen;

    public XiangqiBoard Board { get; } = new();
    public GameSettings Settings { get; private set; } = new();
    public GameOutcome Outcome { get; private set; } = GameOutcome.InProgress;
    public GameEndReason EndReason { get; private set; } = GameEndReason.None;

    public IReadOnlyList<MoveRecord> History => _history;
    public string InitialFen => _initialFen;
    public PieceColor CurrentTurn => Board.SideToMove;
    public bool IsInCheck => Board.IsInCheck(Board.SideToMove);
    public bool IsGameOver => Outcome != GameOutcome.InProgress;
    public bool IsHumanTurn => !IsGameOver && CurrentTurn == Settings.PlayerSide;
    public Move? LastMove => _history.Count > 0 ? _history[^1].Move : null;

    public GameSession()
    {
        StartNewGame(new GameSettings());
    }

    public void StartNewGame(GameSettings settings)
    {
        Settings = settings;
        Board.LoadStartPosition(settings.FirstMover);
        _initialFen = Board.ToFen();
        _history.Clear();
        Outcome = GameOutcome.InProgress;
        EndReason = GameEndReason.None;
    }

    public void UpdateDifficulty(Difficulty difficulty)
    {
        Settings = Settings with { Difficulty = difficulty };
    }

    public List<Move> GetLegalMovesForPiece(Position from) =>
        IsGameOver ? [] : Board.GetLegalMovesForPiece(from);

    public bool TryMakeMove(Position from, Position to, out Move? appliedMove)
    {
        appliedMove = null;
        if (IsGameOver)
            return false;

        if (!Board.TryFindLegalMove(from, to, out Move? legalMove) || legalMove is null)
            return false;

        return CommitLegalMove(legalMove, out appliedMove);
    }

    public bool TryMakeUciMove(string uci, out Move? appliedMove)
    {
        appliedMove = null;
        if (IsGameOver)
            return false;

        if (!Board.TryParseUciMove(uci, out Move? legalMove) || legalMove is null)
            return false;

        return CommitLegalMove(legalMove, out appliedMove);
    }

    private bool CommitLegalMove(Move legalMove, out Move? appliedMove)
    {
        string notation = ChineseNotationFormatter.Format(Board, legalMove);
        Move formatted = legalMove with { ChineseNotation = notation };

        Board.ApplyMoveUnchecked(formatted);
        bool causedCheck = Board.IsInCheck(Board.SideToMove);
        string fenAfter = Board.ToFen();
        string posKey = Board.ToPositionKey();

        _history.Add(new MoveRecord(_history.Count + 1, formatted, fenAfter, posKey, causedCheck));
        EvaluateEndCondition();

        appliedMove = formatted;
        return true;
    }

    public bool CanUndo => _history.Count > 0;

    /// <summary>
    /// Undoes a single ply (half-move).
    /// </summary>
    public bool UndoOnePly()
    {
        if (_history.Count == 0)
            return false;

        _history.RemoveAt(_history.Count - 1);
        RebuildBoardFromHistory();
        return true;
    }

    /// <summary>
    /// Undoes back to the human player's turn (typically 2 plies in vs-AI mode,
    /// or 1 ply if it is currently the AI's turn or the game just ended on a human move).
    /// Returns the number of plies undone.
    /// </summary>
    public int UndoToHumanTurn()
    {
        if (_history.Count == 0)
            return 0;

        int undone = 0;

        // If AI moved first and only 1 ply was made (AI's opening move), don't undo past AI's first move
        // unless human wants to restart. Actually, undoing to previous human turn means:
        // Remove 1 ply first; if after removing 1 ply it's still AI's turn and history isn't empty, remove 1 more.
        if (_history.Count == 1 && _history[0].Move.MovedPiece.Color != Settings.PlayerSide)
        {
            return 0;
        }

        _history.RemoveAt(_history.Count - 1);
        undone++;
        RebuildBoardFromHistory();

        if (CurrentTurn != Settings.PlayerSide && _history.Count > 0)
        {
            _history.RemoveAt(_history.Count - 1);
            undone++;
            RebuildBoardFromHistory();
        }

        return undone;
    }

    /// <summary>
    /// Restores a complete game state from an initial FEN, settings, and UCI move list.
    /// </summary>
    public void Restore(GameSettings settings, string initialFen, IReadOnlyList<string> uciMoves)
    {
        Settings = settings;
        Board.LoadFen(initialFen);
        _initialFen = Board.ToFen();
        _history.Clear();
        Outcome = GameOutcome.InProgress;
        EndReason = GameEndReason.None;

        foreach (string uci in uciMoves)
        {
            if (!TryMakeUciMove(uci, out _))
                throw new InvalidOperationException($"Saved move '{uci}' is illegal for the current board state.");
        }
    }

    private void RebuildBoardFromHistory()
    {
        if (_history.Count == 0)
        {
            Board.LoadFen(_initialFen);
        }
        else
        {
            Board.LoadFen(_history[^1].FenAfterMove);
        }

        Outcome = GameOutcome.InProgress;
        EndReason = GameEndReason.None;
        EvaluateEndCondition();
    }

    private void EvaluateEndCondition()
    {
        var legalMoves = Board.GetAllLegalMoves();
        if (legalMoves.Count == 0)
        {
            // In Xiangqi, both checkmate (将死) and stalemate (困毙) are a loss for the side with no legal moves.
            bool inCheck = Board.IsInCheck(Board.SideToMove);
            Outcome = Board.SideToMove == PieceColor.Red ? GameOutcome.BlackWin : GameOutcome.RedWin;
            EndReason = inCheck ? GameEndReason.Checkmate : GameEndReason.Stalemate;
            return;
        }

        if (Board.HalfMoveClock >= SixtyMoveHalfMoveLimit)
        {
            Outcome = GameOutcome.Draw;
            EndReason = GameEndReason.SixtyMoveRule;
            return;
        }

        // Threefold repetition check
        string currentKey = Board.ToPositionKey();
        int count = 0;
        var initialBoard = new XiangqiBoard();
        initialBoard.LoadFen(_initialFen);
        if (initialBoard.ToPositionKey() == currentKey)
            count++;

        foreach (MoveRecord rec in _history)
        {
            if (rec.PositionKeyAfterMove == currentKey)
                count++;
        }

        if (count >= 3)
        {
            Outcome = GameOutcome.Draw;
            EndReason = GameEndReason.RepetitionDraw;
            return;
        }

        Outcome = GameOutcome.InProgress;
        EndReason = GameEndReason.None;
    }
}
