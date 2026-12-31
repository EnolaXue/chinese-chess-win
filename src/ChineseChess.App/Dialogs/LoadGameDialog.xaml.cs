using System.Windows;
using System.Windows.Input;
using ChineseChess.Core.Models;
using ChineseChess.Core.Persistence;

namespace ChineseChess.App.Dialogs;

public sealed class SaveSlotViewItem
{
    public SaveSlotSummary Summary { get; }

    public string DisplayTitle => Summary.IsAutoSave ? $"[自动存档] {Summary.Title}" : Summary.Title;

    public string StatusBadge => Summary.Outcome switch
    {
        GameOutcome.InProgress => "对局中",
        GameOutcome.RedWin => "红胜",
        GameOutcome.BlackWin => "黑胜",
        GameOutcome.Draw => "和棋",
        _ => ""
    };

    public string DetailsText =>
        $"{Summary.SavedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  |  执{Summary.PlayerSide.ToChineseName()}  |  {Summary.Difficulty.ToChineseName()}  |  共 {Summary.MoveCount} 步";

    public SaveSlotViewItem(SaveSlotSummary summary)
    {
        Summary = summary;
    }
}

public partial class LoadGameDialog : Window
{
    private readonly GameSaveService _saveService;

    public SaveSlotSummary? SelectedSave { get; private set; }

    public LoadGameDialog(GameSaveService saveService)
    {
        InitializeComponent();
        _saveService = saveService;
        RefreshList();
    }

    private void RefreshList()
    {
        var items = _saveService.ListAllSaves().Select(s => new SaveSlotViewItem(s)).ToList();
        SavesListBox.ItemsSource = items;
        EmptyHintText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (items.Count > 0)
            SavesListBox.SelectedIndex = 0;
        UpdateButtonStates();
    }

    private void UpdateButtonStates()
    {
        bool hasSelection = SavesListBox.SelectedItem is SaveSlotViewItem;
        LoadButton.IsEnabled = hasSelection;
        DeleteButton.IsEnabled = hasSelection;
    }

    private void OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        UpdateButtonStates();
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SavesListBox.SelectedItem is SaveSlotViewItem item)
        {
            SelectedSave = item.Summary;
            DialogResult = true;
        }
    }

    private void OnLoadClick(object sender, RoutedEventArgs e)
    {
        if (SavesListBox.SelectedItem is SaveSlotViewItem item)
        {
            SelectedSave = item.Summary;
            DialogResult = true;
        }
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (SavesListBox.SelectedItem is not SaveSlotViewItem item)
            return;

        var res = MessageBox.Show(
            this,
            $"确定要删除存档“{item.DisplayTitle}”吗？删除后无法恢复。",
            "确认删除",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (res == MessageBoxResult.Yes)
        {
            _saveService.DeleteSave(item.Summary.FilePath);
            RefreshList();
        }
    }
}
