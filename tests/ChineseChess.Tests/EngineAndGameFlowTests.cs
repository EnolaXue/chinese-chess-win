using System.Diagnostics;
using ChineseChess.Core.Engine;
using ChineseChess.Core.Models;
using ChineseChess.Core.Rules;
using Xunit;

namespace ChineseChess.Tests;

public class EngineAndGameFlowTests
{
    private static string GetRepoEnginePath()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string candidate = Path.Combine(dir, "engine", EngineConfig.LocalFileName);
            if (File.Exists(candidate))
                return candidate;
            string? parent = Directory.GetParent(dir)?.FullName;
            if (parent is null) break;
            dir = parent;
        }
        throw new FileNotFoundException("Cannot locate engine/fairy-stockfish-xiangqi.exe for tests.");
    }

    [Fact]
    public void EngineIntegrityCheck_ValidatesRealBinary_AndRejectsTamperedCopy()
    {
        string enginePath = GetRepoEnginePath();
        Assert.True(FairyStockfishEngine.VerifyEngineFile(enginePath, EngineConfig.ExpectedSha256, out string actual));
        Assert.Equal(EngineConfig.ExpectedSha256, actual, ignoreCase: true);

        string tempFake = Path.Combine(Path.GetTempPath(), $"fake_engine_{Guid.NewGuid():N}.exe");
        try
        {
            File.WriteAllText(tempFake, "not a real engine");
            Assert.False(FairyStockfishEngine.VerifyEngineFile(tempFake, EngineConfig.ExpectedSha256, out _));
        }
        finally
        {
            if (File.Exists(tempFake)) File.Delete(tempFake);
        }
    }

    [Fact]
    public async Task FullHumanVsAiFlow_Undo_Difficulties_AndCleanEngineExit()
    {
        string enginePath = GetRepoEnginePath();
        int? enginePid;

        await using (var engine = new FairyStockfishEngine(enginePath))
        {
            await engine.InitializeAsync();
            Assert.True(engine.IsRunning);
            enginePid = engine.ProcessId;
            Assert.NotNull(enginePid);

            var session = new GameSession();
            session.StartNewGame(new GameSettings(PieceColor.Red, PieceColor.Red, Difficulty.Beginner));

            // Play 6 plies (3 human moves + 3 AI responses across all 3 difficulties)
            Difficulty[] diffs = [Difficulty.Beginner, Difficulty.Normal, Difficulty.Advanced];
            string[] humanMoves = ["h3e3", "h1g3", "i1h1"];

            for (int i = 0; i < 3; i++)
            {
                session.UpdateDifficulty(diffs[i]);
                Assert.True(session.TryMakeUciMove(humanMoves[i], out _));
                Assert.False(session.IsHumanTurn);

                string? aiUci = await engine.GetBestMoveAsync(session.Board.ToFen(), session.Settings.Difficulty);
                Assert.False(string.IsNullOrWhiteSpace(aiUci));
                Assert.True(session.TryMakeUciMove(aiUci!, out _), $"Engine returned illegal move: {aiUci}");
                Assert.True(session.IsHumanTurn);
            }

            Assert.Equal(6, session.History.Count);

            // Test UndoToHumanTurn (removes 2 plies back to ply 4)
            int undone = session.UndoToHumanTurn();
            Assert.Equal(2, undone);
            Assert.Equal(4, session.History.Count);
            Assert.Equal(PieceColor.Red, session.CurrentTurn);
        }

        // Verify zero residual engine process after dispose
        await Task.Delay(150);
        bool stillAlive = false;
        try
        {
            using var p = Process.GetProcessById(enginePid!.Value);
            stillAlive = !p.HasExited;
        }
        catch (ArgumentException)
        {
            stillAlive = false;
        }
        Assert.False(stillAlive, "Engine process must exit cleanly on dispose.");
    }
}
