using System.Windows;
using ClearMind.Core;

namespace ClearMind;

public partial class App : Application
{
    private Mutex? instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        instance = new Mutex(true, @"Local\ClearMind.677762.v01", out var created);
        if (!created)
        {
            MessageBox.Show("净空已在运行，请切换到现有窗口。", "净空");
            Shutdown();
            return;
        }
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var app = new MainWindow(local);
            MainWindow = app;
            app.Show();
            app.Start(e.Args);
        }
        catch (Exception ex) when (LocalFiles.Expected(ex))
        {
            MessageBox.Show("无法确认当前用户的本地应用数据目录。为保护文件，本次不启动清理。", "净空");
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        instance?.Dispose();
        base.OnExit(e);
    }
}
