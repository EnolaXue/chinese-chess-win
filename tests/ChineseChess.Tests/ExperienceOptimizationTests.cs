using ChineseChess.Core.Engine;
using ChineseChess.Core.Persistence;
using Xunit;

namespace ChineseChess.Tests;

public class ExperienceOptimizationTests
{
    [Fact]
    public void AiResponseTiming_PadsOnlyWhenUnderMinimum()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(1200), AiResponseTiming.ComputeRemainingDelay(TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromMilliseconds(750), AiResponseTiming.ComputeRemainingDelay(TimeSpan.FromMilliseconds(450)));
        Assert.Equal(TimeSpan.Zero, AiResponseTiming.ComputeRemainingDelay(TimeSpan.FromMilliseconds(1200)));
        Assert.Equal(TimeSpan.Zero, AiResponseTiming.ComputeRemainingDelay(TimeSpan.FromMilliseconds(1850)));
    }

    [Fact]
    public void AppPreferencesService_DefaultsSoundOn_AndPersistsToggle()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"chinesechess_prefs_{Guid.NewGuid():N}");
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            var svc = new AppPreferencesService(settingsPath);

            // Default when file does not exist
            AppPreferences initial = svc.Load();
            Assert.True(initial.SoundEnabled);
            Assert.True(initial.AutoCheckUpdates);

            // Persist off and last run version
            svc.Save(new AppPreferences { SoundEnabled = false, AutoCheckUpdates = false, LastRunVersion = "1.0.1" });
            AppPreferences reloaded = svc.Load();
            Assert.False(reloaded.SoundEnabled);
            Assert.False(reloaded.AutoCheckUpdates);
            Assert.Equal("1.0.1", reloaded.LastRunVersion);

            // Persist back on
            svc.Save(new AppPreferences { SoundEnabled = true, AutoCheckUpdates = true, LastRunVersion = "1.0.1" });
            Assert.True(svc.Load().SoundEnabled);
            Assert.True(svc.Load().AutoCheckUpdates);

            // Corrupted file falls back safely to default (sound on)
            File.WriteAllText(settingsPath, "{not-valid-json");
            Assert.True(svc.Load().SoundEnabled);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SoundAssets_Exist_AreValidPcmWav_AndAreDistinct()
    {
        string dir = AppContext.BaseDirectory;
        string? repoRoot = null;
        for (int i = 0; i < 8; i++)
        {
            string candidate = Path.Combine(dir, "src", "ChineseChess.App", "Assets", "Sounds");
            if (Directory.Exists(candidate))
            {
                repoRoot = candidate;
                break;
            }
            string? parent = Directory.GetParent(dir)?.FullName;
            if (parent is null) break;
            dir = parent;
        }

        Assert.NotNull(repoRoot);
        string playerPath = Path.Combine(repoRoot!, "move_player.wav");
        string aiPath = Path.Combine(repoRoot!, "move_ai.wav");

        Assert.True(File.Exists(playerPath));
        Assert.True(File.Exists(aiPath));

        byte[] playerBytes = File.ReadAllBytes(playerPath);
        byte[] aiBytes = File.ReadAllBytes(aiPath);

        Assert.True(playerBytes.Length > 44);
        Assert.True(aiBytes.Length > 44);

        // Verify RIFF/WAVE headers
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(playerBytes, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(playerBytes, 8, 4));
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(aiBytes, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(aiBytes, 8, 4));

        // Verify player and AI sounds are clearly distinct (different content and length)
        Assert.False(playerBytes.SequenceEqual(aiBytes));
        Assert.NotEqual(playerBytes.Length, aiBytes.Length);
    }
}
