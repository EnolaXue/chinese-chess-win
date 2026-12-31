using ChineseChess.Core.Models;

namespace ChineseChess.Core.Persistence;

public sealed class SaveFileV1
{
    public int SchemaVersion { get; set; } = 1;
    public string SaveId { get; set; } = "";
    public string Title { get; set; } = "";
    public bool IsAutoSave { get; set; }
    public DateTimeOffset SavedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public PieceColor PlayerSide { get; set; } = PieceColor.Red;
    public PieceColor FirstMover { get; set; } = PieceColor.Red;
    public Difficulty Difficulty { get; set; } = Difficulty.Normal;

    public string InitialFen { get; set; } = "";
    public string CurrentFen { get; set; } = "";
    public PieceColor CurrentTurn { get; set; } = PieceColor.Red;
    public GameOutcome Outcome { get; set; } = GameOutcome.InProgress;
    public GameEndReason EndReason { get; set; } = GameEndReason.None;

    public List<string> UciMoves { get; set; } = [];
}

public sealed record SaveSlotSummary(
    string FilePath,
    string SaveId,
    string Title,
    bool IsAutoSave,
    DateTimeOffset SavedAtUtc,
    PieceColor PlayerSide,
    Difficulty Difficulty,
    int MoveCount,
    GameOutcome Outcome,
    bool RecoveredFromBackup);

public sealed record LoadSaveResult(
    bool Success,
    SaveFileV1? Data,
    bool RecoveredFromBackup,
    string? ErrorMessage);
