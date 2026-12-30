using System.Windows;

namespace KeroTrade;

public partial class App : Application { }

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 1 && args[0] == "--smoke") return Smoke.Run(args[1]);
        Velopack.VelopackApp.Build().Run();
        using var one = new Mutex(true, "KeroTrade.SingleInstance", out var first);
        if (!first) { Native.ShowExisting(); return 0; }
        var app = new App();
        app.InitializeComponent();
        app.DispatcherUnhandledException += (_, e) =>
        {
            MessageBox.Show("出了點問題：" + e.Exception.Message, "KeroTrade");
            e.Handled = true;
        };
        return app.Run(new MainWindow(new Store(Store.DefaultPath)));
    }
}
