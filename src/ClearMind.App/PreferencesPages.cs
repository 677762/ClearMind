using System.Windows;
using System.Windows.Controls;
using ClearMind.Core;
using static ClearMind.Ui;

namespace ClearMind;

public partial class MainWindow
{
    private void ShowHistory()
    {
        Header("清理记录", "只在本机保留最近 200 次汇总，不保存文件名或路径。");
        try
        {
            var data = storage.List();
            if (data.Count == 0)
            {
                Body.Children.Add(EmptyTool("\uE81C", "暂无清理记录", "清理完成后可在此查看汇总。只读扫描不会留下记录。", "前往磁盘清理", () => Go(Page.Clean), Teal, "#E0F7F2"));
                return;
            }
            if (!Model.PreviewOnly) Actions.Children.Add(ActionButton("清空记录", () => ClearHistory(false), "Neutral"));
            foreach (var r in data)
            {
                var title = Split(Text($"{r.Time.ToLocalTime():yyyy-MM-dd  HH:mm:ss}", 16, bold: true), Text($"规则 v{r.Rules}", 13, Muted));
                Body.Children.Add(Gap(Card(Stack(title,
                    Text($"选中 {r.Selected}　·　成功 {r.Succeeded}　·　跳过 {r.Skipped}　·　失败 {r.Failed}　·　未处理 {r.Pending}", 14, Muted, top: 10),
                    Text($"已删除 {Size(r.Deleted)}　·　磁盘可用空间{Delta(r.FreeChange)}", 14, Teal, true, 10)), padding: 18), bottom: 14));
            }
        }
        catch (Exception ex) when (StorageError(ex))
        {
            Body.Children.Clear();
            Body.Children.Add(Text("无法读取本机记录。可以清空汇总后重新开始。"));
            Actions.Children.Clear();
            if (!Model.PreviewOnly) Actions.Children.Add(ActionButton("清空记录", () => ClearHistory(false), "Neutral"));
        }
    }

    private void ClearHistory(bool fromSettings)
    {
        if (MessageBox.Show(this, "清空所有本机清理汇总？这不会处理任何原文件。", "清空记录",
             MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try { storage.ClearHistory(); if (fromSettings) ShowOptions(); else ShowHistory(); }
        catch (Exception ex) when (StorageError(ex)) { Alert("未能清空记录，请检查写入权限。"); }
    }

    private void ShowOptions()
    {
        Header("设置", "只在本机保存汇总。每次清理都需要重新核对和确认。");
        Reload();
        if (settingsError)
        {
            Body.Children.Add(Card(Stack(Text("无法读取本地设置，已暂停清理。", 16, bold: true),
                Text(@"请检查 %LOCALAPPDATA%\ClearMind\settings.json 的格式及访问权限。修正后重试。", 14, Muted, top: 8),
                Gap(ActionButton("重新读取", ShowOptions), 18))));
            return;
        }
        var remember = new CheckBox
        {
            Content = "在本机保存清理汇总", IsChecked = settings.KeepHistory,
            FontSize = 15, Foreground = Paint(Ink), VerticalContentAlignment = VerticalAlignment.Center,
            IsEnabled = !Model.PreviewOnly
        };
        remember.Click += (_, _) =>
        {
            try { storage.Save(storage.Load() with { KeepHistory = remember.IsChecked == true }); }
            catch (Exception ex) when (StorageError(ex)) { Alert("设置未能保存，请检查本地目录。"); }
            ShowOptions();
        };
        var clear = ActionButton("清空记录", () => ClearHistory(true), "Neutral");
        clear.IsEnabled = !Model.PreviewOnly;
        Body.Children.Add(Card(Stack(Split(Text("清理记录", 18, bold: true), clear),
            Gap(remember, 12), Text("关闭后不再保存新的汇总。清空记录只移除本机汇总，原文件和设置保持不变。", 14, Muted, top: 12))));
        Body.Children.Add(Card(Stack(Text("清理范围", 18, bold: true),
            Text("Temp 分类扫描包含子目录。可手选旧临时文件、日志和部分缓存。不建议删除的项目需要单独确认。", 14, Muted, top: 12),
            Text("快速扫描仅检查 Temp 第一层满 14 天的 .tmp 和 CrashDumps 第一层满 30 天的 .dmp。", 14, Muted, top: 8),
            Text("不会删除文件夹、链接、虚拟磁盘、源码、存档等受保护项目，不请求管理员权限。", 14, Muted, top: 8)), 16));
        if (settings.ProtectedPaths.Length > 0)
            Body.Children.Add(Text($"沿用旧版的 {settings.ProtectedPaths.Length} 条保护设置。", 14, Teal, top: 14));
        Body.Children.Add(Text($"净空 ClearMind　·　v0.2.0-preview.1　·　规则 v{Catalog.Version}", 13, Muted, top: 18));
    }
}
