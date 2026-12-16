using System.Windows;
using System.Windows.Controls;
using ClearMind.Core;
using static ClearMind.Ui;

namespace ClearMind;

public partial class MainWindow : Window
{
    private enum Page { Home, Clean, Analyze, Inspect, History, Options }
    private readonly RadioButton[] tabs;
    internal WorkspaceViewModel Model { get; }
    private IRecordStore storage => Model.Records;
    private Settings settings = Settings.Default;
    private bool settingsError;
    private CancellationTokenSource? running;

    internal MainWindow(WorkspaceViewModel model)
    {
        Model = model;
        DataContext = model;
        InitializeComponent();
        var area = SystemParameters.WorkArea;
        if (area.Width > 0 && area.Height > 0)
        {
            MinHeight = Math.Min(MinHeight, area.Height);
            MinWidth = Math.Min(MinWidth, area.Width);
            Height = Math.Min(Height, area.Height);
            Width = Math.Min(Width, area.Width);
        }
        tabs = Navigation.Children.OfType<RadioButton>().ToArray();
        Reload();
        Closing += (_, e) =>
        {
            if (running == null) return;
            running.Cancel();
            e.Cancel = true;
            Model.Subtitle = "正在停止，请等当前项目处理完毕后再关闭。";
        };
    }

    internal void Start(string[] args)
    {
        if (args is ["--scan"]) Model.PreviewOnly = true;
        if (Model.PreviewOnly) Title = "净空 ClearMind · 只读预览";
        else if (Model.IsDemo) Title = "净空 ClearMind · 演示数据";
        if (args is ["--scan"]) { Go(Page.Clean); Scan(); return; }
        Page? destination = args switch
        {
            [] or ["--page", "home"] => Page.Home,
            ["--page", "clean"] => Page.Clean,
            ["--page", "analyze"] => Page.Analyze,
            ["--page", "inspect"] => Page.Inspect,
            ["--page", "history"] => Page.History,
            ["--page", "settings"] => Page.Options,
            _ => null
        };
        Go(destination ?? Page.Home);
        if (destination == null) Model.Subtitle = "未识别启动参数，未自动执行任何操作。";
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
        Model.Heading = title;
        Model.Subtitle = subtitle;
        Actions.Children.Clear();
        FilterBar.Children.Clear();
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
        var button = ActionButton("停止", () => { cts.Cancel(); Model.Subtitle = "正在停止…"; }, "Neutral");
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
        finally { button.IsEnabled = false; Navigation.IsEnabled = true; running = null; }
    }

    private bool lastTemp;
    private void Scan() => BeginScan(false);
    private void ScanTemp() => BeginScan(true);
    private void Rescan() => BeginScan(lastTemp);

    private async void BeginScan(bool temp)
    {
        if (running != null || Model.Reviewing) return;
        lastTemp = temp && Model.Files is Cleaner;
        Model.ResetScan();
        Model.Report = null;
        historyWarning = null;
        Reload();
        if (!settingsError)
        {
            Model.Scan = lastTemp && Model.Files is Cleaner cleaner
                ? await Run("Temp 分类扫描", "正在检查当前用户的临时目录和子目录，仅统计文件属性…", cleaner.ScanTemp)
                : await Run("磁盘清理", "正在只读检查两个指定目录…", Model.Files.Scan);
        }
        ShowClean();
        if (Model.Scan == null && !settingsError) Model.Subtitle = "扫描已停止，未保留选择。";
    }
}
