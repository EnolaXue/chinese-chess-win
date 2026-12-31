using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChineseChess.Core.Models;
using ChineseChess.Core.Rules;

namespace ChineseChess.Core.Persistence;

public sealed class GameSaveService
{
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public string RootDirectory { get; }
    public string AutoSavePath => Path.Combine(RootDirectory, "autosave.json");
    public string ManualSavesDirectory => Path.Combine(RootDirectory, "manual");

    public GameSaveService(string? customRootDirectory = null)
    {
        RootDirectory = string.IsNullOrWhiteSpace(customRootDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ChineseChess",
                "Saves")
            : customRootDirectory;

        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(ManualSavesDirectory);
    }

    public SaveFileV1 CreateSnapshot(GameSession session, string title, bool isAutoSave, string? saveId = null)
    {
        return new SaveFileV1
        {
            SchemaVersion = CurrentSchemaVersion,
            SaveId = string.IsNullOrWhiteSpace(saveId) ? Guid.NewGuid().ToString("N")[..12] : saveId,
            Title = string.IsNullOrWhiteSpace(title) ? "未命名棋局" : title.Trim(),
            IsAutoSave = isAutoSave,
            SavedAtUtc = DateTimeOffset.UtcNow,
            PlayerSide = session.Settings.PlayerSide,
            FirstMover = session.Settings.FirstMover,
            Difficulty = session.Settings.Difficulty,
            InitialFen = session.InitialFen,
            CurrentFen = session.Board.ToFen(),
            CurrentTurn = session.CurrentTurn,
            Outcome = session.Outcome,
            EndReason = session.EndReason,
            UciMoves = session.History.Select(h => h.Move.UciString).ToList()
        };
    }

    public void SaveAuto(GameSession session)
    {
        SaveFileV1 snapshot = CreateSnapshot(session, "自动存档", isAutoSave: true, saveId: "autosave");
        WriteAtomicallyWithBackup(AutoSavePath, snapshot);
    }

    public string SaveManual(GameSession session, string? customTitle = null)
    {
        string title = string.IsNullOrWhiteSpace(customTitle)
            ? $"棋局 {DateTime.Now:yyyy-MM-dd HH:mm}"
            : customTitle.Trim();

        string saveId = $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}";
        string path = Path.Combine(ManualSavesDirectory, $"{saveId}.json");

        SaveFileV1 snapshot = CreateSnapshot(session, title, isAutoSave: false, saveId: saveId);
        WriteAtomicallyWithBackup(path, snapshot);
        return path;
    }

    public LoadSaveResult LoadAutoSave() => LoadFromFile(AutoSavePath);

    public LoadSaveResult LoadFromFile(string filePath)
    {
        string backupPath = GetBackupPath(filePath);

        if (TryReadAndValidate(filePath, out SaveFileV1? primary, out string? primaryError))
        {
            return new LoadSaveResult(true, primary, RecoveredFromBackup: false, ErrorMessage: null);
        }

        if (File.Exists(backupPath) && TryReadAndValidate(backupPath, out SaveFileV1? backup, out _))
        {
            // Self-heal primary from valid backup
            try
            {
                WriteAtomicallyWithoutOverwritingBackup(filePath, backup!);
            }
            catch { }

            return new LoadSaveResult(true, backup, RecoveredFromBackup: true, ErrorMessage: null);
        }

        return new LoadSaveResult(
            false,
            null,
            RecoveredFromBackup: false,
            ErrorMessage: primaryError ?? "存档文件不存在或已损坏。");
    }

    public List<SaveSlotSummary> ListAllSaves()
    {
        var list = new List<SaveSlotSummary>();

        if (File.Exists(AutoSavePath) || File.Exists(GetBackupPath(AutoSavePath)))
        {
            LoadSaveResult autoRes = LoadFromFile(AutoSavePath);
            if (autoRes.Success && autoRes.Data is not null)
            {
                list.Add(ToSummary(AutoSavePath, autoRes.Data, autoRes.RecoveredFromBackup));
            }
        }

        if (Directory.Exists(ManualSavesDirectory))
        {
            foreach (string file in Directory.EnumerateFiles(ManualSavesDirectory, "*.json"))
            {
                LoadSaveResult res = LoadFromFile(file);
                if (res.Success && res.Data is not null)
                {
                    list.Add(ToSummary(file, res.Data, res.RecoveredFromBackup));
                }
            }
        }

        return list
            .OrderByDescending(s => s.IsAutoSave)
            .ThenByDescending(s => s.SavedAtUtc)
            .ToList();
    }

    public void DeleteSave(string filePath)
    {
        if (File.Exists(filePath))
            File.Delete(filePath);

        string bak = GetBackupPath(filePath);
        if (File.Exists(bak))
            File.Delete(bak);
    }

    public static void RestoreIntoSession(SaveFileV1 save, GameSession session)
    {
        var settings = new GameSettings(save.PlayerSide, save.FirstMover, save.Difficulty);
        session.Restore(settings, save.InitialFen, save.UciMoves);
    }

    private static SaveSlotSummary ToSummary(string path, SaveFileV1 data, bool recovered) => new(
        FilePath: path,
        SaveId: data.SaveId,
        Title: data.Title,
        IsAutoSave: data.IsAutoSave,
        SavedAtUtc: data.SavedAtUtc,
        PlayerSide: data.PlayerSide,
        Difficulty: data.Difficulty,
        MoveCount: data.UciMoves.Count,
        Outcome: data.Outcome,
        RecoveredFromBackup: recovered);

    private static string GetBackupPath(string filePath) => filePath + ".bak";

    private static void WriteAtomicallyWithBackup(string targetPath, SaveFileV1 data)
    {
        string? dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string tempPath = targetPath + ".tmp";
        string backupPath = GetBackupPath(targetPath);
        string json = JsonSerializer.Serialize(data, JsonOptions);

        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(fs, new UTF8Encoding(false)))
        {
            writer.Write(json);
            writer.Flush();
            fs.Flush(flushToDisk: true);
        }

        if (File.Exists(targetPath))
        {
            // Keep last known-good primary as .bak before swapping
            if (TryReadAndValidate(targetPath, out _, out _))
            {
                File.Copy(targetPath, backupPath, overwrite: true);
            }
        }

        File.Move(tempPath, targetPath, overwrite: true);
    }

    private static void WriteAtomicallyWithoutOverwritingBackup(string targetPath, SaveFileV1 data)
    {
        string tempPath = targetPath + ".tmp";
        string json = JsonSerializer.Serialize(data, JsonOptions);

        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(fs, new UTF8Encoding(false)))
        {
            writer.Write(json);
            writer.Flush();
            fs.Flush(flushToDisk: true);
        }

        File.Move(tempPath, targetPath, overwrite: true);
    }

    private static bool TryReadAndValidate(string path, out SaveFileV1? data, out string? error)
    {
        data = null;
        error = null;

        if (!File.Exists(path))
        {
            error = "存档文件不存在。";
            return false;
        }

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            SaveFileV1? parsed = JsonSerializer.Deserialize<SaveFileV1>(json, JsonOptions);
            if (parsed is null)
            {
                error = "存档内容为空。";
                return false;
            }

            if (parsed.SchemaVersion != CurrentSchemaVersion)
            {
                error = $"不支持的存档版本：{parsed.SchemaVersion}。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(parsed.InitialFen))
            {
                error = "存档缺少初始局面数据。";
                return false;
            }

            // Replay moves on a throwaway session to guarantee structural and rule integrity
            var probe = new GameSession();
            RestoreIntoSession(parsed, probe);

            data = parsed;
            return true;
        }
        catch (Exception ex)
        {
            error = $"存档文件损坏或无法解析：{ex.Message}";
            return false;
        }
    }
}
