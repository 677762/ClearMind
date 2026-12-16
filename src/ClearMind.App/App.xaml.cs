using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using ClearMind.Core;

namespace ClearMind;

public partial class App : Application
{
    private const string InstanceName = @"Local\ClearMind.677762.v01";
    private Mutex? instance;
    private EventWaitHandle? wake;
    private RegisteredWaitHandle? listener;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            // Create the signal first so a rapid second launch cannot miss a starting window.
            wake = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Show");
            instance = new Mutex(false, InstanceName, out var created);
            if (!created)
            {
                GrantForegroundToFirstInstance();
                wake.Set();
                Shutdown();
                return;
            }
            var app = new MainWindow(WorkspaceViewModel.Create());
            MainWindow = app;
            app.Show();
            app.Start(e.Args);
            listener = ThreadPool.RegisterWaitForSingleObject(wake, (_, _) =>
            {
                if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(RestoreWindow);
            }, null, Timeout.Infinite, false);
        }
        catch (Exception ex) when (LocalFiles.Expected(ex) || ex is WaitHandleCannotBeOpenedException)
        {
            MessageBox.Show("无法确认本地目录或已有窗口。本次未启动清理。", "净空");
            Shutdown(1);
        }
    }

    private static void GrantForegroundToFirstInstance()
    {
        using var current = Process.GetCurrentProcess();
        foreach (var process in Process.GetProcessesByName(current.ProcessName))
        {
            using (process)
            {
                try
                {
                    if (process.Id != current.Id && process.SessionId == current.SessionId &&
                        string.Equals(process.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                        AllowSetForegroundWindow(process.Id);
                }
                catch (Exception ex) when (LocalFiles.Expected(ex) || ex is InvalidOperationException) { }
            }
        }
    }

    internal void RestoreWindow()
    {
        if (MainWindow is not { IsVisible: true } main) return;
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        var active = main.OwnedWindows.OfType<Window>().LastOrDefault(w => w.IsVisible) ?? main;
        if (active.WindowState == WindowState.Minimized) active.WindowState = WindowState.Normal;
        active.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        instance?.Dispose();
        wake?.Dispose();
        base.OnExit(e);
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
