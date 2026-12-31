using ChineseChess.Core.Models;

namespace ChineseChess.Core.Rules;

/// <summary>
/// Formats moves in traditional Chinese Xiangqi notation (e.g., 炮二平五, 马八进七).
/// </summary>
public static class ChineseNotationFormatter
{
    private static readonly string[] RedNumbers = ["", "一", "二", "三", "四", "五", "六", "七", "八", "九"];
    private static readonly string[] BlackNumbers = ["", "１", "２", "３", "４", "５", "６", "７", "８", "９"];

    public static string Format(XiangqiBoard boardBeforeMove, Move move)
    {
        Piece piece = move.MovedPiece;
        bool isRed = piece.Color == PieceColor.Red;

        int fromFile = isRed ? (9 - move.From.Col) : (move.From.Col + 1);
        int toFile = isRed ? (9 - move.To.Col) : (move.To.Col + 1);
        string[] nums = isRed ? RedNumbers : BlackNumbers;

        // Check if another identical piece of the same color is on the same column
        var sameColRows = new List<int>();
        for (int r = 0; r < XiangqiBoard.Rows; r++)
        {
            Piece p = boardBeforeMove[r, move.From.Col];
            if (!p.IsEmpty && p.Color == piece.Color && p.Type == piece.Type)
                sameColRows.Add(r);
        }

        string prefix;
        if (sameColRows.Count == 2 && piece.Type is not (PieceType.Advisor or PieceType.Elephant))
        {
            // For Red, smaller row is closer to enemy (前). For Black, larger row is closer to enemy (前).
            bool isFront = isRed
                ? move.From.Row == sameColRows.Min()
                : move.From.Row == sameColRows.Max();
            prefix = (isFront ? "前" : "后") + piece.ChineseChar;
        }
        else if (sameColRows.Count > 2)
        {
            // Rare case: 3+ pawns on same file
            sameColRows.Sort();
            if (!isRed) sameColRows.Reverse();
            int idx = sameColRows.IndexOf(move.From.Row);
            string rankLabel = idx switch
            {
                0 => "前",
                int i when i == sameColRows.Count - 1 => "后",
                _ => "中"
            };
            prefix = rankLabel + piece.ChineseChar;
        }
        else
        {
            prefix = piece.ChineseChar + nums[fromFile];
        }

        int rowDelta = isRed ? (move.From.Row - move.To.Row) : (move.To.Row - move.From.Row);
        string action;
        string target;

        if (rowDelta == 0)
        {
            action = "平";
            target = nums[toFile];
        }
        else
        {
            action = rowDelta > 0 ? "进" : "退";
            bool usesDestinationFile = piece.Type is PieceType.Horse or PieceType.Advisor or PieceType.Elephant;
            target = usesDestinationFile ? nums[toFile] : nums[Math.Abs(rowDelta)];
        }

        return prefix + action + target;
    }
}
