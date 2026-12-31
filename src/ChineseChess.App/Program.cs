using System.Windows;
using ChineseChess.App.Services;
using Velopack;

namespace ChineseChess.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must run first so Velopack install/update/uninstall hooks execute cleanly
        VelopackApp.Build().Run();

        using var singleInstance = new SingleInstanceService();
        if (!singleInstance.TryAcquire())
        {
            singleInstance.SignalExistingInstance();
            return;
        }

        var app = new App { SingleInstance = singleInstance };
        app.InitializeComponent();
        app.Run();
    }
}
