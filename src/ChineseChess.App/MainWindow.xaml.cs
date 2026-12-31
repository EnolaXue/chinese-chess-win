using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ChineseChess.App.Dialogs;
using ChineseChess.App.Services;
using ChineseChess.Core.Engine;
using ChineseChess.Core.Models;
using ChineseChess.Core.Persistence;
using ChineseChess.Core.Rules;

namespace ChineseChess.App;

public partial class MainWindow : Window
{
    private readonly GameSession _session = new();
    private readonly GameSaveService _saveService = new();
    private readonly AppPreferencesService _preferencesService = new();
    private readonly SoundService _soundService = new();
    private readonly UpdateService _updateService = new();
    private readonly FairyStockfishEngine _engine;

    private AppPreferences _preferences;
    private Position? _selectedPosition;
    private List<Move> _selectedLegalMoves = [];
    private CancellationTokenSource? _aiCts;
    private long _turnGeneration;
    private bool _isAiThinking;
    private bool _isClosing;
    private bool _suppressSettingEvents;
    private bool _engineReady;
    private bool _justUpdatedFromPrevious;
    private string? _engineError;

    public MainWindow()
    {
        InitializeComponent();

        _preferences = _preferencesService.Load();
        _soundService.IsEnabled = _preferences.SoundEnabled;

        string enginePath = ResolveEnginePath();
        _engine = new FairyStockfishEngine(enginePath);

        string currentVer = _updateService.CurrentVersion;
        VersionText.Text = $"v{currentVer}";

        // Detect first launch after an upgrade without extra files or network calls
        if (!string.IsNullOrWhiteSpace(_preferences.LastRunVersion) &&
            !string.Equals(_preferences.LastRunVersion, currentVer, StringComparison.OrdinalIgnoreCase))
        {
            _justUpdatedFromPrevious = true;
            SetUpdateStatus(UpdateStatusKind.Updated);
        }

        if (!string.Equals(_preferences.LastRunVersion, currentVer, StringComparison.OrdinalIgnoreCase))
        {
            _preferences.LastRunVersion = currentVer;
            SafeSavePreferences();
        }

        SyncSettingsToUi();

        Loaded += OnWindowLoaded;
        Closing += OnWindowClosing;
    }

    private static string ResolveEnginePath()
    {
        string primary = Path.Combine(AppContext.BaseDirectory, "engine", EngineConfig.LocalFileName);
        if (File.Exists(primary))
            return primary;

        // Dev fallback when running directly from bin/Debug/net10.0-windows
        string devPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "engine", EngineConfig.LocalFileName));
        if (File.Exists(devPath))
            return devPath;

        return primary;
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        // 1. Try restoring autosave if present
        TryRestoreAutoSaveOnStartup();
        RefreshBoardAndUi();

        // 2. Start non-blocking async update check in background
        _ = CheckUpdatesInBackgroundAsync();

        // 3. Initialize Fairy-Stockfish engine asynchronously
        await InitializeEngineAsync();

        // 4. If it is AI's turn (e.g., player chose Black or resumed on AI turn), start AI move
        if (_engineReady && !_session.IsGameOver && !_session.IsHumanTurn)
        {
            await TriggerAiTurnAsync();
        }
    }

    private void TryRestoreAutoSaveOnStartup()
    {
        if (!File.Exists(_saveService.AutoSavePath) && !File.Exists(_saveService.AutoSavePath + ".bak"))
            return;

        LoadSaveResult res = _saveService.LoadAutoSave();
        if (res.Success && res.Data is not null)
        {
            try
            {
                GameSaveService.RestoreIntoSession(res.Data, _session);
                SyncSettingsToUi();
                if (res.RecoveredFromBackup)
                {
                    SubStatusText.Text = "检测到上次自动存档异常，已从备份自动恢复。";
                }
            }
            catch
            {
                _session.StartNewGame(new GameSettings());
            }
        }
    }

    private async Task InitializeEngineAsync()
    {
        try
        {
            SubStatusText.Text = "正在启动象棋引擎...";
            await _engine.InitializeAsync();
            _engineReady = true;
            _engineError = null;
            RefreshBoardAndUi();
        }
        catch (Exception ex)
        {
            _engineReady = false;
            _engineError = ex.Message;
            RefreshBoardAndUi();
            MessageBox.Show(
                this,
                $"象棋引擎初始化失败，无法进行电脑对弈：\n\n{ex.Message}",
                "引擎错误",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void SetUpdateStatus(UpdateStatusKind status, string? targetVersion = null, int? progressPercent = null)
    {
        void Apply()
        {
            UpdateStatusText.Text = UpdateService.FormatStatusText(status, targetVersion, progressPercent);
        }

        if (Dispatcher.CheckAccess())
            Apply();
        else if (!_isClosing)
            Dispatcher.BeginInvoke(Apply);
    }

    private async Task CheckUpdatesInBackgroundAsync()
    {
        if (!_preferences.AutoCheckUpdates)
        {
            if (!_justUpdatedFromPrevious)
                SetUpdateStatus(UpdateStatusKind.Disabled);
            return;
        }

        if (!_justUpdatedFromPrevious)
        {
            SetUpdateStatus(UpdateStatusKind.Checking);
        }

        UpdateCheckResult res = await _updateService.CheckForUpdatesAsync();
        if (_isClosing)
            return;

        Dispatcher.Invoke(() =>
        {
            if (res.UpdateAvailable && !string.IsNullOrEmpty(res.TargetVersion))
            {
                _justUpdatedFromPrevious = false;
                SetUpdateStatus(UpdateStatusKind.UpdateAvailable, res.TargetVersion);
                UpdateButton.Content = "立即更新";
                UpdateButton.Visibility = Visibility.Visible;
            }
            else if (res.IsPortable)
            {
                if (!_justUpdatedFromPrevious)
                    SetUpdateStatus(UpdateStatusKind.Portable);
            }
            else if (res.Failed)
            {
                if (!_justUpdatedFromPrevious)
                    SetUpdateStatus(UpdateStatusKind.CheckFailed);
            }
            else
            {
                if (!_justUpdatedFromPrevious)
                    SetUpdateStatus(UpdateStatusKind.UpToDate);
            }
        });
    }

    private async void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_isAiThinking)
        {
            MessageBox.Show(this, "电脑正在思考中，请等待当前步完成后再更新。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            "将自动保存当前棋局并下载安装新版本，安装完成后程序会自动重启。\n是否现在更新？",
            "更新软件",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        SafeAutoSave();
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "更新中";
        SetUpdateStatus(UpdateStatusKind.Downloading, progressPercent: 0);

        var progress = new Progress<int>(p =>
            SetUpdateStatus(UpdateStatusKind.Downloading, progressPercent: p));

        var (success, error) = await _updateService.DownloadAndApplyAsync(
            progress,
            onReadyToRestart: () => SetUpdateStatus(UpdateStatusKind.WaitingForRestart));

        if (!success && !_isClosing)
        {
            UpdateButton.IsEnabled = true;
            UpdateButton.Content = "重试更新";
            SetUpdateStatus(UpdateStatusKind.UpdateFailed);
            MessageBox.Show(this, error ?? "更新失败。", "更新提示", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnBoardIntersectionClicked(object? sender, Position clicked)
    {
        if (_isAiThinking || _session.IsGameOver || !_session.IsHumanTurn)
            return;

        Piece clickedPiece = _session.Board[clicked];

        // Selecting own piece
        if (!clickedPiece.IsEmpty && clickedPiece.Color == _session.CurrentTurn)
        {
            if (_selectedPosition == clicked)
            {
                ClearSelection();
            }
            else
            {
                _selectedPosition = clicked;
                _selectedLegalMoves = _session.GetLegalMovesForPiece(clicked);
            }
            RefreshBoardAndUi();
            return;
        }

        // Moving selected piece to target
        if (_selectedPosition is { } from)
        {
            Piece capturedBeforeMove = _session.Board[clicked];
            if (_session.TryMakeMove(from, clicked, out Move? appliedMove) && appliedMove is not null)
            {
                long playerMoveTimestamp = Stopwatch.GetTimestamp();
                long moveGen = _turnGeneration;

                ClearSelection();
                SafeAutoSave();
                _soundService.PlayPlayerMove();
                RefreshBoardAndUi();

                Task<bool> animTask = BoardControl.AnimateMoveAsync(
                    appliedMove,
                    capturedBeforeMove.IsEmpty ? null : capturedBeforeMove);

                if (_session.IsGameOver)
                {
                    bool animCompleted = await animTask;
                    if (!_isClosing && moveGen == _turnGeneration && animCompleted && _session.IsGameOver)
                    {
                        ShowGameOverMessage();
                    }
                }
                else if (_engineReady)
                {
                    await TriggerAiTurnAsync(playerMoveTimestamp);
                }
            }
            else
            {
                ClearSelection();
                RefreshBoardAndUi();
            }
        }
    }

    private async Task TriggerAiTurnAsync(long? responseStartTimestamp = null)
    {
        if (_isClosing || !_engineReady || _session.IsGameOver || _session.IsHumanTurn)
            return;

        CancelAiThinking();
        long gen = _turnGeneration;
        long startTimestamp = responseStartTimestamp ?? Stopwatch.GetTimestamp();

        _aiCts = new CancellationTokenSource();
        CancellationToken token = _aiCts.Token;

        _isAiThinking = true;
        ClearSelection();
        RefreshBoardAndUi();

        try
        {
            string fen = _session.Board.ToFen();
            Difficulty diff = _session.Settings.Difficulty;
            string? bestUci = await _engine.GetBestMoveAsync(fen, diff, token);

            if (_isClosing || gen != _turnGeneration || token.IsCancellationRequested)
                return;

            // Only pad remaining time up to 1200ms; never extend searches already >= 1200ms
            TimeSpan elapsed = Stopwatch.GetElapsedTime(startTimestamp);
            TimeSpan remainingDelay = AiResponseTiming.ComputeRemainingDelay(elapsed);
            if (remainingDelay > TimeSpan.Zero)
            {
                await Task.Delay(remainingDelay, token);
            }

            if (_isClosing || gen != _turnGeneration || token.IsCancellationRequested)
                return;

            Move? appliedAiMove = null;
            Piece capturedBeforeMove = Piece.Empty;

            if (!string.IsNullOrEmpty(bestUci) && _session.Board.TryParseUciMove(bestUci, out Move? parsedMove) && parsedMove is not null)
            {
                capturedBeforeMove = _session.Board[parsedMove.To];
                if (_session.TryMakeUciMove(bestUci, out appliedAiMove))
                {
                    SafeAutoSave();
                }
            }
            else if (!_session.IsGameOver)
            {
                // Fallback: if engine returned null/illegal on edge case, pick first legal move
                var fallbackMoves = _session.Board.GetAllLegalMoves();
                if (fallbackMoves.Count > 0)
                {
                    capturedBeforeMove = _session.Board[fallbackMoves[0].To];
                    if (_session.TryMakeUciMove(fallbackMoves[0].UciString, out appliedAiMove))
                    {
                        SafeAutoSave();
                    }
                }
            }

            if (appliedAiMove is not null)
            {
                _isAiThinking = false;
                RefreshBoardAndUi();
                _soundService.PlayAiMove();

                bool animCompleted = await BoardControl.AnimateMoveAsync(
                    appliedAiMove,
                    capturedBeforeMove.IsEmpty ? null : capturedBeforeMove);

                if (!_isClosing && gen == _turnGeneration && !token.IsCancellationRequested && animCompleted && _session.IsGameOver)
                {
                    ShowGameOverMessage();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on undo / restart / load / close
        }
        catch (Exception ex)
        {
            if (!_isClosing && gen == _turnGeneration && !token.IsCancellationRequested)
            {
                MessageBox.Show(this, $"电脑走棋时发生异常：{ex.Message}", "引擎提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (!_isClosing && gen == _turnGeneration)
            {
                _isAiThinking = false;
                RefreshBoardAndUi();
            }
        }
    }

    private void CancelAiThinking()
    {
        unchecked { _turnGeneration++; }
        try { _aiCts?.Cancel(); } catch { }
        _aiCts?.Dispose();
        _aiCts = null;
        _isAiThinking = false;
        BoardControl.CancelAnimation();
    }

    private async void OnUndoClick(object sender, RoutedEventArgs e)
    {
        if (!_session.CanUndo)
            return;

        CancelAiThinking();
        int undone = _session.UndoToHumanTurn();
        if (undone > 0)
        {
            ClearSelection();
            SafeAutoSave();
            RefreshBoardAndUi();

            if (_engineReady && !_session.IsGameOver && !_session.IsHumanTurn)
            {
                await TriggerAiTurnAsync();
            }
        }
    }

    private async void OnRestartClick(object sender, RoutedEventArgs e)
    {
        if (_session.History.Count > 0 && !_session.IsGameOver)
        {
            var res = MessageBox.Show(
                this,
                "当前棋局尚未结束，确定要重新开始吗？",
                "重新开始",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes)
                return;
        }

        await StartFreshGameWithCurrentUiSettingsAsync();
    }

    private async Task StartFreshGameWithCurrentUiSettingsAsync()
    {
        CancelAiThinking();
        ClearSelection();
        GameSettings settings = ReadSettingsFromUi();
        _session.StartNewGame(settings);
        SafeAutoSave();
        RefreshBoardAndUi();

        if (_engineReady && !_session.IsHumanTurn)
        {
            await TriggerAiTurnAsync();
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        string defaultTitle = $"棋局 {DateTime.Now:yyyy-MM-dd HH:mm}";
        var dlg = new SaveGameDialog(defaultTitle) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _saveService.SaveManual(_session, dlg.SaveTitle);
                MessageBox.Show(this, $"棋局“{dlg.SaveTitle}”已保存。", "保存成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"保存棋局失败：{ex.Message}", "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private async void OnLoadClick(object sender, RoutedEventArgs e)
    {
        var dlg = new LoadGameDialog(_saveService) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.SelectedSave is null)
            return;

        CancelAiThinking();
        ClearSelection();

        LoadSaveResult res = _saveService.LoadFromFile(dlg.SelectedSave.FilePath);
        if (!res.Success || res.Data is null)
        {
            MessageBox.Show(this, res.ErrorMessage ?? "加载存档失败。", "加载失败", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        try
        {
            GameSaveService.RestoreIntoSession(res.Data, _session);
            SyncSettingsToUi();
            SafeAutoSave();
            RefreshBoardAndUi();

            if (res.RecoveredFromBackup)
            {
                MessageBox.Show(this, "原存档文件有损坏，已自动从备份恢复完整棋局。", "备份恢复", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            if (_engineReady && !_session.IsGameOver && !_session.IsHumanTurn)
            {
                await TriggerAiTurnAsync();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"恢复棋局失败：{ex.Message}", "加载失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnDifficultyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingEvents || !IsLoaded)
            return;

        Difficulty diff = ReadDifficultyFromUi();
        _session.UpdateDifficulty(diff);
        SafeAutoSave();
    }

    private async void OnSideOrFirstMoverChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingEvents || !IsLoaded)
            return;

        if (_session.History.Count > 0 && !_session.IsGameOver)
        {
            var res = MessageBox.Show(
                this,
                "切换红黑方或先手设置将重新开始一局，是否继续？",
                "切换设置",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (res != MessageBoxResult.Yes)
            {
                SyncSettingsToUi();
                return;
            }
        }

        await StartFreshGameWithCurrentUiSettingsAsync();
    }

    private void ClearSelection()
    {
        _selectedPosition = null;
        _selectedLegalMoves = [];
    }

    private void SafeAutoSave()
    {
        try
        {
            _saveService.SaveAuto(_session);
        }
        catch
        {
            // Never interrupt gameplay if disk write temporarily fails
        }
    }

    private void OnSoundToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingEvents)
            return;

        bool enabled = SoundToggle.IsChecked == true;
        _preferences.SoundEnabled = enabled;
        _soundService.IsEnabled = enabled;
        SafeSavePreferences();
    }

    private void SafeSavePreferences()
    {
        try
        {
            _preferencesService.Save(_preferences);
        }
        catch
        {
            // Never interrupt gameplay if disk write temporarily fails
        }
    }

    private void OnAutoUpdateToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingEvents)
            return;

        bool enabled = AutoUpdateToggle.IsChecked == true;
        _preferences.AutoCheckUpdates = enabled;
        SafeSavePreferences();

        if (!enabled)
        {
            UpdateButton.Visibility = Visibility.Collapsed;
            if (!_justUpdatedFromPrevious)
                SetUpdateStatus(UpdateStatusKind.Disabled);
        }
        else if (IsLoaded && !_justUpdatedFromPrevious)
        {
            SetUpdateStatus(UpdateStatusKind.Idle);
        }
    }

    private void SyncSettingsToUi()
    {
        _suppressSettingEvents = true;
        try
        {
            DifficultyCombo.SelectedIndex = _session.Settings.Difficulty switch
            {
                Difficulty.Beginner => 0,
                Difficulty.Normal => 1,
                Difficulty.Advanced => 2,
                _ => 1
            };
            PlayerSideCombo.SelectedIndex = _session.Settings.PlayerSide == PieceColor.Red ? 0 : 1;
            FirstMoverCombo.SelectedIndex = _session.Settings.FirstMover == PieceColor.Red ? 0 : 1;
            SoundToggle.IsChecked = _preferences.SoundEnabled;
            AutoUpdateToggle.IsChecked = _preferences.AutoCheckUpdates;
        }
        finally
        {
            _suppressSettingEvents = false;
        }
    }

    private Difficulty ReadDifficultyFromUi() => DifficultyCombo.SelectedIndex switch
    {
        0 => Difficulty.Beginner,
        2 => Difficulty.Advanced,
        _ => Difficulty.Normal
    };

    private GameSettings ReadSettingsFromUi() => new(
        PlayerSide: PlayerSideCombo.SelectedIndex == 1 ? PieceColor.Black : PieceColor.Red,
        FirstMover: FirstMoverCombo.SelectedIndex == 1 ? PieceColor.Black : PieceColor.Red,
        Difficulty: ReadDifficultyFromUi());

    private void RefreshBoardAndUi()
    {
        bool flipped = _session.Settings.PlayerSide == PieceColor.Black;
        BoardControl.IsInteractive = !_isAiThinking && !_session.IsGameOver && _session.IsHumanTurn;
        BoardControl.UpdateState(_session.Board, _selectedPosition, _selectedLegalMoves, _session.LastMove, flipped);

        // Turn indicator & status
        if (_session.IsGameOver)
        {
            TurnDot.Fill = new SolidColorBrush(Color.FromRgb(139, 69, 19));
            TurnStatusText.Text = FormatOutcomeHeadline();
            SubStatusText.Text = FormatEndReasonDetail();
            CheckBadge.Visibility = Visibility.Collapsed;
        }
        else
        {
            bool redTurn = _session.CurrentTurn == PieceColor.Red;
            TurnDot.Fill = new SolidColorBrush(redTurn ? Color.FromRgb(186, 26, 26) : Color.FromRgb(28, 36, 46));
            TurnStatusText.Text = $"当前行棋：{_session.CurrentTurn.ToChineseName()}";

            if (_engineError is not null)
                SubStatusText.Text = "引擎未就绪，请检查安装文件";
            else if (!_engineReady)
                SubStatusText.Text = "正在启动象棋引擎...";
            else if (_isAiThinking)
                SubStatusText.Text = "电脑思考中，请稍候...";
            else if (_session.IsHumanTurn)
                SubStatusText.Text = $"轮到您走棋（您执{_session.Settings.PlayerSide.ToChineseName()}）";
            else
                SubStatusText.Text = "等待电脑行棋...";

            CheckBadge.Visibility = _session.IsInCheck ? Visibility.Visible : Visibility.Collapsed;
        }

        // Last move display
        if (_session.LastMove is { } last)
        {
            string mover = last.MovedPiece.Color.ToChineseName();
            LastMoveText.Text = $"上一步：{mover} {last.ChineseNotation}";
        }
        else
        {
            LastMoveText.Text = "上一步：尚未落子";
        }

        // Buttons
        bool canHumanUndo = _session.CanUndo && !(_session.History.Count == 1 && _session.History[0].Move.MovedPiece.Color != _session.Settings.PlayerSide);
        UndoButton.IsEnabled = canHumanUndo;

        // Move history list
        var lines = new List<string>(_session.History.Count);
        foreach (MoveRecord rec in _session.History)
        {
            string sideTag = rec.Move.MovedPiece.Color == PieceColor.Red ? "红" : "黑";
            string checkTag = rec.CausedCheck ? " [将军]" : "";
            lines.Add($"{rec.PlyIndex,2}. [{sideTag}] {rec.Move.ChineseNotation}{checkTag}");
        }
        HistoryListBox.ItemsSource = lines;
        if (lines.Count > 0)
            HistoryListBox.ScrollIntoView(lines[^1]);
    }

    private string FormatOutcomeHeadline() => _session.Outcome switch
    {
        GameOutcome.RedWin => "对局结束：红方获胜！",
        GameOutcome.BlackWin => "对局结束：黑方获胜！",
        GameOutcome.Draw => "对局结束：双方和棋",
        _ => "对局中"
    };

    private string FormatEndReasonDetail()
    {
        string winner = _session.Outcome switch
        {
            GameOutcome.RedWin => _session.Settings.PlayerSide == PieceColor.Red ? "恭喜您赢得本局！" : "电脑获胜，欢迎再来一局。",
            GameOutcome.BlackWin => _session.Settings.PlayerSide == PieceColor.Black ? "恭喜您赢得本局！" : "电脑获胜，欢迎再来一局。",
            GameOutcome.Draw => "本局平手，旗鼓相当！",
            _ => ""
        };

        string reason = _session.EndReason switch
        {
            GameEndReason.Checkmate => "（绝杀将死）",
            GameEndReason.Stalemate => "（困毙无子可走）",
            GameEndReason.SixtyMoveRule => "（60回合自然限着判和）",
            GameEndReason.RepetitionDraw => "（三次重复局面判和）",
            _ => ""
        };

        return $"{winner}{reason}";
    }

    private void ShowGameOverMessage()
    {
        MessageBox.Show(
            this,
            $"{FormatOutcomeHeadline()}\n{FormatEndReasonDetail()}",
            "对局结束",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        _isClosing = true;
        CancelAiThinking();
        SafeAutoSave();
        _soundService.Dispose();
        _engine.Dispose();
    }
}
