using System.Text;
using System.Text.RegularExpressions;
using ChineseChess.Core.Models;

namespace ChineseChess.Core.Rules;

public sealed partial class XiangqiBoard
{
    public const int Rows = 10;
    public const int Cols = 9;

    public const string StandardStartFen =
        "rnbakabnr/9/1c5c1/p1p1p1p1p/9/9/P1P1P1P1P/1C5C1/9/RNBAKABNR w - - 0 1";

    private readonly Piece[,] _grid = new Piece[Rows, Cols];

    public PieceColor SideToMove { get; private set; } = PieceColor.Red;
    public int HalfMoveClock { get; private set; }
    public int FullMoveNumber { get; private set; } = 1;

    public Piece this[int row, int col] => _grid[row, col];
    public Piece this[Position pos] => _grid[pos.Row, pos.Col];

    public XiangqiBoard()
    {
        LoadStartPosition(PieceColor.Red);
    }

    public XiangqiBoard Clone()
    {
        var copy = new XiangqiBoard();
        Array.Copy(_grid, copy._grid, _grid.Length);
        copy.SideToMove = SideToMove;
        copy.HalfMoveClock = HalfMoveClock;
        copy.FullMoveNumber = FullMoveNumber;
        return copy;
    }

    public void LoadStartPosition(PieceColor firstMover = PieceColor.Red)
    {
        string side = firstMover == PieceColor.Red ? "w" : "b";
        LoadFen($"rnbakabnr/9/1c5c1/p1p1p1p1p/9/9/P1P1P1P1P/1C5C1/9/RNBAKABNR {side} - - 0 1");
    }

    public void LoadFen(string fen)
    {
        if (string.IsNullOrWhiteSpace(fen))
            throw new ArgumentException("FEN cannot be empty.", nameof(fen));

        string[] parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            throw new FormatException($"Invalid FEN: {fen}");

        string[] rows = parts[0].Split('/');
        if (rows.Length != Rows)
            throw new FormatException($"FEN must have 10 rows, got {rows.Length}.");

        Array.Clear(_grid);

        for (int r = 0; r < Rows; r++)
        {
            int c = 0;
            foreach (char ch in rows[r])
            {
                if (ch is >= '1' and <= '9')
                {
                    c += ch - '0';
                }
                else if (Piece.TryFromFenChar(ch, out Piece piece))
                {
                    if (c >= Cols)
                        throw new FormatException($"FEN row {r} exceeds 9 columns.");
                    _grid[r, c] = piece;
                    c++;
                }
                else
                {
                    throw new FormatException($"Unexpected character '{ch}' in FEN row {r}.");
                }
            }
            if (c != Cols)
                throw new FormatException($"FEN row {r} has {c} columns, expected 9.");
        }

        SideToMove = parts[1].Equals("b", StringComparison.OrdinalIgnoreCase)
            ? PieceColor.Black
            : PieceColor.Red;

        HalfMoveClock = parts.Length >= 5 && int.TryParse(parts[4], out int hmc) ? Math.Max(0, hmc) : 0;
        FullMoveNumber = parts.Length >= 6 && int.TryParse(parts[5], out int fmn) ? Math.Max(1, fmn) : 1;
    }

    public string ToFen()
    {
        var sb = new StringBuilder(96);
        for (int r = 0; r < Rows; r++)
        {
            if (r > 0) sb.Append('/');
            int empty = 0;
            for (int c = 0; c < Cols; c++)
            {
                Piece p = _grid[r, c];
                if (p.IsEmpty)
                {
                    empty++;
                }
                else
                {
                    if (empty > 0)
                    {
                        sb.Append(empty);
                        empty = 0;
                    }
                    sb.Append(p.ToFenChar());
                }
            }
            if (empty > 0) sb.Append(empty);
        }

        sb.Append(' ');
        sb.Append(SideToMove == PieceColor.Red ? 'w' : 'b');
        sb.Append(" - - ");
        sb.Append(HalfMoveClock);
        sb.Append(' ');
        sb.Append(FullMoveNumber);
        return sb.ToString();
    }

    /// <summary>
    /// Board + side to move key for repetition detection (excludes move clocks).
    /// </summary>
    public string ToPositionKey()
    {
        string fen = ToFen();
        int secondSpace = fen.IndexOf(' ', fen.IndexOf(' ') + 1);
        return secondSpace > 0 ? fen[..secondSpace] : fen;
    }

    public Position? FindKing(PieceColor color)
    {
        for (int r = 0; r < Rows; r++)
        {
            for (int c = 0; c < Cols; c++)
            {
                Piece p = _grid[r, c];
                if (!p.IsEmpty && p.Color == color && p.Type == PieceType.King)
                    return new Position(r, c);
            }
        }
        return null;
    }

    public bool AreKingsFacing()
    {
        Position? redKing = FindKing(PieceColor.Red);
        Position? blackKing = FindKing(PieceColor.Black);
        if (redKing is null || blackKing is null)
            return false;
        if (redKing.Value.Col != blackKing.Value.Col)
            return false;

        int col = redKing.Value.Col;
        int minRow = Math.Min(redKing.Value.Row, blackKing.Value.Row);
        int maxRow = Math.Max(redKing.Value.Row, blackKing.Value.Row);
        for (int r = minRow + 1; r < maxRow; r++)
        {
            if (!_grid[r, col].IsEmpty)
                return false;
        }
        return true;
    }

    public bool IsInCheck(PieceColor color)
    {
        Position? kingPos = FindKing(color);
        if (kingPos is null)
            return true;

        if (AreKingsFacing())
            return true;

        PieceColor attacker = color.Opposite();
        int kr = kingPos.Value.Row;
        int kc = kingPos.Value.Col;

        // Check orthogonal rays for Chariot and Cannon
        ReadOnlySpan<(int dr, int dc)> ortho = [(-1, 0), (1, 0), (0, -1), (0, 1)];
        foreach (var (dr, dc) in ortho)
        {
            int r = kr + dr;
            int c = kc + dc;
            bool jumped = false;
            while (r is >= 0 and < Rows && c is >= 0 and < Cols)
            {
                Piece p = _grid[r, c];
                if (!p.IsEmpty)
                {
                    if (!jumped)
                    {
                        if (p.Color == attacker && p.Type == PieceType.Chariot)
                            return true;
                        jumped = true;
                    }
                    else
                    {
                        if (p.Color == attacker && p.Type == PieceType.Cannon)
                            return true;
                        break;
                    }
                }
                r += dr;
                c += dc;
            }
        }

        // Check Horse attacks (note: leg is adjacent to the attacking horse!)
        ReadOnlySpan<(int dr, int dc, int legDr, int legDc)> horseChecks =
        [
            (-2, -1, -1, -1), (-2, 1, -1, 1),
            (2, -1, 1, -1),   (2, 1, 1, 1),
            (-1, -2, -1, -1), (1, -2, 1, -1),
            (-1, 2, -1, 1),   (1, 2, 1, 1)
        ];
        foreach (var (dr, dc, legDr, legDc) in horseChecks)
        {
            int hr = kr + dr;
            int hc = kc + dc;
            if (hr is >= 0 and < Rows && hc is >= 0 and < Cols)
            {
                Piece p = _grid[hr, hc];
                if (!p.IsEmpty && p.Color == attacker && p.Type == PieceType.Horse)
                {
                    int lr = kr + legDr;
                    int lc = kc + legDc;
                    if (_grid[lr, lc].IsEmpty)
                        return true;
                }
            }
        }

        // Check Soldier attacks
        // If defender is Red, attacking Black soldier moves downward (+1) or sideways if crossed river (r >= 5)
        // So an attacking Black soldier could be at (kr - 1, kc), (kr, kc - 1), or (kr, kc + 1)
        int forwardFromKing = color == PieceColor.Red ? -1 : 1;
        ReadOnlySpan<(int dr, int dc)> soldierOrigins = [(forwardFromKing, 0), (0, -1), (0, 1)];
        foreach (var (dr, dc) in soldierOrigins)
        {
            int sr = kr + dr;
            int sc = kc + dc;
            if (sr is >= 0 and < Rows && sc is >= 0 and < Cols)
            {
                Piece p = _grid[sr, sc];
                if (!p.IsEmpty && p.Color == attacker && p.Type == PieceType.Soldier)
                {
                    // Sideways attack only valid if soldier has crossed the river
                    if (dc == 0 || HasCrossedRiver(attacker, sr))
                        return true;
                }
            }
        }

        return false;
    }

    public List<Move> GetLegalMovesForPiece(Position from)
    {
        var result = new List<Move>();
        if (!from.IsValid)
            return result;

        Piece piece = _grid[from.Row, from.Col];
        if (piece.IsEmpty || piece.Color != SideToMove)
            return result;

        var pseudoTargets = new List<Position>(16);
        GeneratePseudoLegalTargets(from, piece, pseudoTargets);

        foreach (Position to in pseudoTargets)
        {
            if (WouldLeaveOwnKingSafe(from, to, piece.Color))
            {
                Piece captured = _grid[to.Row, to.Col];
                string uci = $"{from.ToUci()}{to.ToUci()}";
                result.Add(new Move(from, to, piece, captured, uci));
            }
        }

        return result;
    }

    public List<Move> GetAllLegalMoves()
    {
        var moves = new List<Move>(40);
        for (int r = 0; r < Rows; r++)
        {
            for (int c = 0; c < Cols; c++)
            {
                Piece p = _grid[r, c];
                if (!p.IsEmpty && p.Color == SideToMove)
                {
                    moves.AddRange(GetLegalMovesForPiece(new Position(r, c)));
                }
            }
        }
        return moves;
    }

    public bool TryFindLegalMove(Position from, Position to, out Move? move)
    {
        foreach (Move m in GetLegalMovesForPiece(from))
        {
            if (m.To == to)
            {
                move = m;
                return true;
            }
        }
        move = null;
        return false;
    }

    public bool TryParseUciMove(string uci, out Move? move)
    {
        move = null;
        if (string.IsNullOrWhiteSpace(uci))
            return false;

        Match match = UciMoveRegex().Match(uci.Trim().ToLowerInvariant());
        if (!match.Success)
            return false;

        if (!Position.TryParseUci(match.Groups[1].Value, out Position from) ||
            !Position.TryParseUci(match.Groups[2].Value, out Position to))
            return false;

        return TryFindLegalMove(from, to, out move);
    }

    public void ApplyMoveUnchecked(Move move)
    {
        _grid[move.To.Row, move.To.Col] = move.MovedPiece;
        _grid[move.From.Row, move.From.Col] = Piece.Empty;

        if (move.CapturedPiece.IsEmpty)
            HalfMoveClock++;
        else
            HalfMoveClock = 0;

        if (SideToMove == PieceColor.Black)
            FullMoveNumber++;

        SideToMove = SideToMove.Opposite();
    }

    private bool WouldLeaveOwnKingSafe(Position from, Position to, PieceColor moverColor)
    {
        Piece moved = _grid[from.Row, from.Col];
        Piece captured = _grid[to.Row, to.Col];

        _grid[to.Row, to.Col] = moved;
        _grid[from.Row, from.Col] = Piece.Empty;

        bool safe = !IsInCheck(moverColor);

        _grid[from.Row, from.Col] = moved;
        _grid[to.Row, to.Col] = captured;
        return safe;
    }

    private void GeneratePseudoLegalTargets(Position from, Piece piece, List<Position> targets)
    {
        int r = from.Row;
        int c = from.Col;

        switch (piece.Type)
        {
            case PieceType.King:
                GenerateKingTargets(r, c, piece.Color, targets);
                break;
            case PieceType.Advisor:
                GenerateAdvisorTargets(r, c, piece.Color, targets);
                break;
            case PieceType.Elephant:
                GenerateElephantTargets(r, c, piece.Color, targets);
                break;
            case PieceType.Horse:
                GenerateHorseTargets(r, c, piece.Color, targets);
                break;
            case PieceType.Chariot:
                GenerateChariotTargets(r, c, piece.Color, targets);
                break;
            case PieceType.Cannon:
                GenerateCannonTargets(r, c, piece.Color, targets);
                break;
            case PieceType.Soldier:
                GenerateSoldierTargets(r, c, piece.Color, targets);
                break;
        }
    }

    private void GenerateKingTargets(int r, int c, PieceColor color, List<Position> targets)
    {
        ReadOnlySpan<(int dr, int dc)> dirs = [(-1, 0), (1, 0), (0, -1), (0, 1)];
        foreach (var (dr, dc) in dirs)
        {
            int nr = r + dr;
            int nc = c + dc;
            if (IsInPalace(color, nr, nc) && CanLandOn(nr, nc, color))
                targets.Add(new Position(nr, nc));
        }
    }

    private void GenerateAdvisorTargets(int r, int c, PieceColor color, List<Position> targets)
    {
        ReadOnlySpan<(int dr, int dc)> dirs = [(-1, -1), (-1, 1), (1, -1), (1, 1)];
        foreach (var (dr, dc) in dirs)
        {
            int nr = r + dr;
            int nc = c + dc;
            if (IsInPalace(color, nr, nc) && CanLandOn(nr, nc, color))
                targets.Add(new Position(nr, nc));
        }
    }

    private void GenerateElephantTargets(int r, int c, PieceColor color, List<Position> targets)
    {
        ReadOnlySpan<(int dr, int dc)> dirs = [(-2, -2), (-2, 2), (2, -2), (2, 2)];
        foreach (var (dr, dc) in dirs)
        {
            int nr = r + dr;
            int nc = c + dc;
            if (nr is < 0 or >= Rows || nc is < 0 or >= Cols)
                continue;
            // Cannot cross river
            if (color == PieceColor.Red && nr < 5) continue;
            if (color == PieceColor.Black && nr > 4) continue;

            // Elephant eye (塞象眼)
            int eyeR = r + dr / 2;
            int eyeC = c + dc / 2;
            if (!_grid[eyeR, eyeC].IsEmpty)
                continue;

            if (CanLandOn(nr, nc, color))
                targets.Add(new Position(nr, nc));
        }
    }

    private void GenerateHorseTargets(int r, int c, PieceColor color, List<Position> targets)
    {
        ReadOnlySpan<(int dr, int dc, int legDr, int legDc)> moves =
        [
            (-2, -1, -1, 0), (-2, 1, -1, 0),
            (2, -1, 1, 0),   (2, 1, 1, 0),
            (-1, -2, 0, -1), (1, -2, 0, -1),
            (-1, 2, 0, 1),   (1, 2, 0, 1)
        ];
        foreach (var (dr, dc, legDr, legDc) in moves)
        {
            int nr = r + dr;
            int nc = c + dc;
            if (nr is < 0 or >= Rows || nc is < 0 or >= Cols)
                continue;
            // Horse leg (蹩马腿)
            if (!_grid[r + legDr, c + legDc].IsEmpty)
                continue;
            if (CanLandOn(nr, nc, color))
                targets.Add(new Position(nr, nc));
        }
    }

    private void GenerateChariotTargets(int r, int c, PieceColor color, List<Position> targets)
    {
        ReadOnlySpan<(int dr, int dc)> dirs = [(-1, 0), (1, 0), (0, -1), (0, 1)];
        foreach (var (dr, dc) in dirs)
        {
            int nr = r + dr;
            int nc = c + dc;
            while (nr is >= 0 and < Rows && nc is >= 0 and < Cols)
            {
                Piece p = _grid[nr, nc];
                if (p.IsEmpty)
                {
                    targets.Add(new Position(nr, nc));
                }
                else
                {
                    if (p.Color != color)
                        targets.Add(new Position(nr, nc));
                    break;
                }
                nr += dr;
                nc += dc;
            }
        }
    }

    private void GenerateCannonTargets(int r, int c, PieceColor color, List<Position> targets)
    {
        ReadOnlySpan<(int dr, int dc)> dirs = [(-1, 0), (1, 0), (0, -1), (0, 1)];
        foreach (var (dr, dc) in dirs)
        {
            int nr = r + dr;
            int nc = c + dc;
            bool jumped = false;
            while (nr is >= 0 and < Rows && nc is >= 0 and < Cols)
            {
                Piece p = _grid[nr, nc];
                if (!jumped)
                {
                    if (p.IsEmpty)
                        targets.Add(new Position(nr, nc));
                    else
                        jumped = true;
                }
                else
                {
                    if (!p.IsEmpty)
                    {
                        if (p.Color != color)
                            targets.Add(new Position(nr, nc));
                        break;
                    }
                }
                nr += dr;
                nc += dc;
            }
        }
    }

    private void GenerateSoldierTargets(int r, int c, PieceColor color, List<Position> targets)
    {
        int forward = color == PieceColor.Red ? -1 : 1;
        int nr = r + forward;
        if (nr is >= 0 and < Rows && CanLandOn(nr, c, color))
            targets.Add(new Position(nr, c));

        if (HasCrossedRiver(color, r))
        {
            if (c - 1 >= 0 && CanLandOn(r, c - 1, color))
                targets.Add(new Position(r, c - 1));
            if (c + 1 < Cols && CanLandOn(r, c + 1, color))
                targets.Add(new Position(r, c + 1));
        }
    }

    private bool CanLandOn(int r, int c, PieceColor moverColor)
    {
        Piece target = _grid[r, c];
        return target.IsEmpty || target.Color != moverColor;
    }

    private static bool IsInPalace(PieceColor color, int r, int c)
    {
        if (c is < 3 or > 5) return false;
        return color == PieceColor.Red ? r is >= 7 and <= 9 : r is >= 0 and <= 2;
    }

    private static bool HasCrossedRiver(PieceColor color, int r) =>
        color == PieceColor.Red ? r <= 4 : r >= 5;

    [GeneratedRegex(@"^([a-i](?:10|[1-9]))([a-i](?:10|[1-9]))$")]
    private static partial Regex UciMoveRegex();
}
