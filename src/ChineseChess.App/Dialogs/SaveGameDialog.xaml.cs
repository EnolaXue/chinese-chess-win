using System.Windows;

namespace ChineseChess.App.Dialogs;

public partial class SaveGameDialog : Window
{
    public string SaveTitle => TitleTextBox.Text.Trim();

    public SaveGameDialog(string defaultTitle)
    {
        InitializeComponent();
        TitleTextBox.Text = defaultTitle;
        TitleTextBox.SelectAll();
        Loaded += (_, _) => TitleTextBox.Focus();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
