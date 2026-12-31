using ChineseChess.Core.Models;
using ChineseChess.Core.Persistence;
using ChineseChess.Core.Rules;
using Xunit;

namespace ChineseChess.Tests;

public class SaveAndRecoveryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly GameSaveService _saveService;

    public SaveAndRecoveryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ChineseChessTests_{Guid.NewGuid():N}");
        _saveService = new GameSaveService(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void SaveAndLoad_RestoresFullGameState_History_Settings_AndUndo()
    {
        var original = new GameSession();
        original.StartNewGame(new GameSettings(PieceColor.Black, PieceColor.Red, Difficulty.Advanced));

        Assert.True(original.TryMakeUciMove("h3e3", out _)); // Red cannon
        Assert.True(original.TryMakeUciMove("h10g8", out _)); // Black horse
        Assert.True(original.TryMakeUciMove("h1g3", out _)); // Red horse

        string savedPath = _saveService.SaveManual(original, "测试存档1");
        Assert.True(File.Exists(savedPath));

        LoadSaveResult loaded = _saveService.LoadFromFile(savedPath);
        Assert.True(loaded.Success);
        Assert.False(loaded.RecoveredFromBackup);
        Assert.NotNull(loaded.Data);

        var restored = new GameSession();
        GameSaveService.RestoreIntoSession(loaded.Data!, restored);

        Assert.Equal(original.Board.ToFen(), restored.Board.ToFen());
        Assert.Equal(original.History.Count, restored.History.Count);
        Assert.Equal(original.CurrentTurn, restored.CurrentTurn);
        Assert.Equal(original.LastMove?.UciString, restored.LastMove?.UciString);
        Assert.Equal(PieceColor.Black, restored.Settings.PlayerSide);
        Assert.Equal(PieceColor.Red, restored.Settings.FirstMover);
        Assert.Equal(Difficulty.Advanced, restored.Settings.Difficulty);

        // Undo works seamlessly on restored session
        Assert.True(restored.UndoOnePly());
        Assert.Equal(2, restored.History.Count);
    }

    [Fact]
    public void CorruptedPrimaryAutoSave_AutomaticallyRecoversFromBackup()
    {
        var session = new GameSession();
        Assert.True(session.TryMakeUciMove("h3e3", out _));
        _saveService.SaveAuto(session);

        // Make a second move and save again so .bak holds ply-1 valid save
        Assert.True(session.TryMakeUciMove("h10g8", out _));
        _saveService.SaveAuto(session);

        Assert.True(File.Exists(_saveService.AutoSavePath));
        Assert.True(File.Exists(_saveService.AutoSavePath + ".bak"));

        // Corrupt primary autosave
        File.WriteAllText(_saveService.AutoSavePath, "{ \"schemaVersion\": 1, CORRUPTED_TRUNCATED");

        LoadSaveResult res = _saveService.LoadAutoSave();
        Assert.True(res.Success);
        Assert.True(res.RecoveredFromBackup);
        Assert.NotNull(res.Data);
        Assert.Single(res.Data!.UciMoves);
        Assert.Equal("h3e3", res.Data.UciMoves[0]);

        // Primary file should now be self-healed
        LoadSaveResult secondRead = _saveService.LoadAutoSave();
        Assert.True(secondRead.Success);
        Assert.False(secondRead.RecoveredFromBackup);
    }

    [Fact]
    public void BothPrimaryAndBackupCorrupted_FailsGracefullyWithoutThrowing()
    {
        File.WriteAllText(_saveService.AutoSavePath, "broken");
        File.WriteAllText(_saveService.AutoSavePath + ".bak", "also broken");

        LoadSaveResult res = _saveService.LoadAutoSave();
        Assert.False(res.Success);
        Assert.Null(res.Data);
        Assert.False(string.IsNullOrWhiteSpace(res.ErrorMessage));
    }
}
