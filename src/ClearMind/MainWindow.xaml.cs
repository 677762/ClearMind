using System.Windows;
using System.Windows.Controls;
using ClearMind.Core;
using static ClearMind.Ui;

namespace ClearMind;

public partial class MainWindow : Window
{
    private enum Page { Home, Clean, Analyze, Inspect, History, Options }
    private readonly RadioButton[] tabs;
    private readonly Cleaner engine;
    private readonly Storage storage;
    private Settings settings = Settings.Default;
    private bool settingsError;
    private CancellationTokenSource? running;
    private ScanResult? scan;
    private readonly HashSet<Entry> chosen = [];
    private Analysis? analysis;
    private Inspection? inspection;
    private bool previewOnly;

    internal MainWindow(string local)
    {
        InitializeComponent();
        var area = SystemParameters.WorkArea;
        if (area.Width > 0 && area.Height > 0)
        {
            MinHeight = Math.Min(MinHeight, area.Height);
            Height = Math.Min(Height, area.Height);
            Width = Math.Min(Width, area.Width);
        }
        tabs = Navigation.Children.OfType<RadioButton>().ToArray();
        storage = new(local);
        engine = new(local, () => storage.Load().ProtectedPaths);
        Reload();
        Closing += (_, e) =>
        {
            if (running == null) return;
            running.Cancel();
            e.Cancel = true;
            Subtitle.Text = "正在停止，请等当前项目处理完毕后再关闭。";
        };
    }

    internal void Start(string[] args)
    {
        if (args is ["--scan"])
        {
            previewOnly = true;
            Title = "净空 ClearMind · 只读预览";
            Go(Page.Clean);
            Scan();
        }
        else
        {
            Go(Page.Home);
            if (args.Length > 0) Subtitle.Text = "未识别启动参数，未自动执行任何操作。";
        }
    }

    private void Reload()
    {
        try { settings = storage.Load(); settingsError = false; }
        catch (Exception ex) when (StorageError(ex)) { settingsError = true; }
    }

    private static bool StorageError(Exception ex) => LocalFiles.Expected(ex) || ex is System.Text.Json.JsonException or InvalidDataException;
    private void Go(Page page) => tabs[(int)page].IsChecked = true;

    private void SelectPage(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not RadioButton tab || running != null) return;
        switch ((Page)Array.IndexOf(tabs, tab))
        {
            case Page.Home: ShowHome(); break;
            case Page.Clean: ShowClean(); break;
            case Page.Analyze: ShowAnalysis(); break;
            case Page.Inspect: ShowInspection(); break;
            case Page.History: ShowHistory(); break;
            case Page.Options: ShowOptions(); break;
        }
    }

    private void Header(string title, string subtitle)
    {
        Heading.Text = title;
        Subtitle.Text = subtitle;
        Actions.Children.Clear();
        Body.Children.Clear();
        Footer.Children.Clear();
        Scroller.ScrollToTop();
        AllowDrop = false;
    }

    private void Alert(string message) => MessageBox.Show(this, message, "净空", MessageBoxButton.OK, MessageBoxImage.Information);

    private async Task<T?> Run<T>(string title, string message, Func<CancellationToken, IProgress<ProgressInfo>, T> operation) where T : class
    {
        if (running != null) return null;
        using var cts = new CancellationTokenSource();
        running = cts;
        Navigation.IsEnabled = false;
        Header(title, message);
        var button = ActionButton("停止", () => { cts.Cancel(); Subtitle.Text = "正在停止…"; }, "Neutral");
        Actions.Children.Add(button);
        var status = Text("正在准备…", 16, bold: true);
        Body.Children.Add(Card(Stack(status, Gap(new ProgressBar { IsIndeterminate = true, Height = 6, Foreground = Paint(Teal) }, 24))));
        var progress = new Progress<ProgressInfo>(p =>
        {
            if (running == cts) status.Text = $"已处理 {p.Examined:N0} 项　·　跳过 {p.Skipped:N0} 项　·　{Size(p.Bytes)}";
        });
        try { return await Task.Run(() => operation(cts.Token, progress)); }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) when (StorageError(ex))
        {
            Alert("操作已停止。请检查路径、访问权限及本地设置。\n" + LocalFiles.Reason(ex));
            return null;
        }
        finally { Navigation.IsEnabled = true; running = null; }
    }

    private void ResetScan()
    {
        engine.Invalidate();
        scan = null;
        chosen.Clear();
    }

    private async void Scan()
    {
        if (running != null) return;
        ResetScan();
        report = null;
        historyWarning = null;
        Reload();
        if (!settingsError)
            scan = await Run("磁盘清理", "正在只读检查两个指定目录…", engine.Scan);
        ShowClean();
        if (scan == null && !settingsError) Subtitle.Text = "扫描已停止，未保留选择。";
    }

}
