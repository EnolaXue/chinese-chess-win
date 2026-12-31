using System.Windows;
using ChineseChess.App.Services;

namespace ChineseChess.App;

public partial class App : Application
{
    public SingleInstanceService? SingleInstance { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();

        SingleInstance?.StartListeningForActivation(() =>
        {
            Dispatcher.Invoke(() =>
            {
                if (MainWindow is null) return;
                if (MainWindow.WindowState == WindowState.Minimized)
                    MainWindow.WindowState = WindowState.Normal;
                MainWindow.Activate();
                MainWindow.Topmost = true;
                MainWindow.Topmost = false;
                MainWindow.Focus();
            });
        });
    }
}
