namespace ChineseChess.Core.Models;

public enum PieceColor
{
    Red = 0,
    Black = 1
}

public static class PieceColorExtensions
{
    public static PieceColor Opposite(this PieceColor color) =>
        color == PieceColor.Red ? PieceColor.Black : PieceColor.Red;

    public static string ToChineseName(this PieceColor color) =>
        color == PieceColor.Red ? "红方" : "黑方";
}

public enum PieceType
{
    None = 0,
    King = 1,     // 帅 / 将
    Advisor = 2,  // 仕 / 士
    Elephant = 3, // 相 / 象
    Horse = 4,    // 马
    Chariot = 5,  // 车
    Cannon = 6,   // 炮
    Soldier = 7   // 兵 / 卒
}

public readonly record struct Piece(PieceColor Color, PieceType Type)
{
    public static readonly Piece Empty = new(PieceColor.Red, PieceType.None);
    public bool IsEmpty => Type == PieceType.None;

    public string ChineseChar => Type switch
    {
        PieceType.King => Color == PieceColor.Red ? "帅" : "将",
        PieceType.Advisor => Color == PieceColor.Red ? "仕" : "士",
        PieceType.Elephant => Color == PieceColor.Red ? "相" : "象",
        PieceType.Horse => "马",
        PieceType.Chariot => "车",
        PieceType.Cannon => "炮",
        PieceType.Soldier => Color == PieceColor.Red ? "兵" : "卒",
        _ => ""
    };

    public char ToFenChar()
    {
        char c = Type switch
        {
            PieceType.King => 'k',
            PieceType.Advisor => 'a',
            PieceType.Elephant => 'b',
            PieceType.Horse => 'n',
            PieceType.Chariot => 'r',
            PieceType.Cannon => 'c',
            PieceType.Soldier => 'p',
            _ => '.'
        };
        return Color == PieceColor.Red ? char.ToUpperInvariant(c) : c;
    }

    public static bool TryFromFenChar(char c, out Piece piece)
    {
        PieceColor color = char.IsUpper(c) ? PieceColor.Red : PieceColor.Black;
        PieceType type = char.ToLowerInvariant(c) switch
        {
            'k' => PieceType.King,
            'a' => PieceType.Advisor,
            'b' or 'e' => PieceType.Elephant,
            'n' or 'h' => PieceType.Horse,
            'r' => PieceType.Chariot,
            'c' => PieceType.Cannon,
            'p' => PieceType.Soldier,
            _ => PieceType.None
        };
        if (type == PieceType.None)
        {
            piece = Empty;
            return false;
        }
        piece = new Piece(color, type);
        return true;
    }
}

public readonly record struct Position(int Row, int Col)
{
    public bool IsValid => Row is >= 0 and < 10 && Col is >= 0 and < 9;

    public string ToUci() => $"{(char)('a' + Col)}{10 - Row}";

    public static bool TryParseUci(string s, out Position pos)
    {
        pos = default;
        if (string.IsNullOrEmpty(s) || s.Length < 2 || s.Length > 3)
            return false;

        char file = char.ToLowerInvariant(s[0]);
        if (file < 'a' || file > 'i')
            return false;

        if (!int.TryParse(s[1..], out int rank) || rank < 1 || rank > 10)
            return false;

        pos = new Position(10 - rank, file - 'a');
        return true;
    }
}

public sealed record Move(
    Position From,
    Position To,
    Piece MovedPiece,
    Piece CapturedPiece,
    string UciString,
    string ChineseNotation = "");
