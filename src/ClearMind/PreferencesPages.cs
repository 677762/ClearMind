using System.Windows;
using System.Windows.Controls;
using ClearMind.Core;
using Microsoft.Win32;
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
            Actions.Children.Add(ActionButton("清空记录", ClearHistory, "Neutral"));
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
            Actions.Children.Add(ActionButton("清空记录", ClearHistory, "Neutral"));
        }
    }

    private void ClearHistory()
    {
        if (MessageBox.Show(this, "清空所有本机清理汇总？这不会处理任何原文件。", "清空记录",
             MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try { storage.ClearHistory(); ShowHistory(); }
        catch (Exception ex) when (StorageError(ex)) { Alert("未能清空记录，请检查写入权限。"); }
    }

    private void ShowOptions()
    {
        Header("设置", "保护路径只会缩小清理范围。每次清理都需要重新确认。");
        Reload();
        if (settingsError)
        {
            Body.Children.Add(Card(Stack(Text("无法读取保护设置，已暂停清理。", 16, bold: true),
                Text(@"请检查 %LOCALAPPDATA%\ClearMind\settings.json 的格式、路径及访问权限。修正后重试。", 14, Muted, top: 8),
                Gap(ActionButton("重新读取", ShowOptions), 18))));
            return;
        }
        var protect = Stack(Split(Text("保护路径", 18, bold: true),
            Row(ActionButton("添加文件", () => AddPath(false)), ActionButton("添加文件夹", () => AddPath(true), "", 10))),
            Text("已保护的文件和文件夹内的项目不会进入清理清单。更改后需重新扫描。", 14, Muted, top: 8));
        if (settings.ProtectedPaths.Length == 0) protect.Children.Add(Text("暂无自定义保护路径", 14, Muted, top: 22));
        foreach (var path in settings.ProtectedPaths)
        {
            var remove = ActionButton("解除保护", () =>
            {
                if (MessageBox.Show(this, $"解除以下路径的保护？\n{path}\n\n这不会立即清理文件。", "解除保护",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
                    SaveSettings(settings with { ProtectedPaths = settings.ProtectedPaths.Where(p => p != path).ToArray() });
            }, "Link", 14);
            protect.Children.Add(Gap(Split(Text(path), remove), 12));
        }
        Body.Children.Add(Card(protect));
        var remember = new CheckBox
        {
            Content = "在本机保存清理汇总",
            IsChecked = settings.KeepHistory,
            FontSize = 15,
            Foreground = Paint(Ink),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        remember.Click += (_, _) => SaveSettings(settings with { KeepHistory = remember.IsChecked == true });
        Body.Children.Add(Card(Stack(Split(Text("清理记录", 18, bold: true), ActionButton("清空记录", ClearHistory, "Neutral")),
            Gap(remember, 10), Text("关闭后不再保存新的汇总。清空记录只移除本机汇总，保护路径仍保留。", 14, Muted, top: 10)), 16));
        Body.Children.Add(Text($"净空 ClearMind　·　v0.1 试用版　·　规则 v{Catalog.Version}", 13, Muted, top: 18));
    }

    private void AddPath(bool folder)
    {
        string path;
        if (folder)
        {
            var dialog = new OpenFolderDialog { Title = "添加保护文件夹" };
            if (dialog.ShowDialog(this) != true) return;
            path = dialog.FolderName;
        }
        else
        {
            var dialog = new OpenFileDialog { Title = "添加保护文件", DereferenceLinks = false };
            if (dialog.ShowDialog(this) != true) return;
            path = dialog.FileName;
        }
        try
        {
            path = LocalFiles.Normalize(path);
            using var guard = new LocalFiles.DirectoryGuard(folder ? path : Path.GetDirectoryName(path)!);
            if (!folder)
            {
                using var file = LocalFiles.OpenFile(path);
                _ = LocalFiles.Read(file);
            }
            if (LocalFiles.Covered(path, settings.ProtectedPaths)) { Alert("这条路径已经受到保护。"); return; }
            SaveSettings(settings with { ProtectedPaths = [.. settings.ProtectedPaths, path] });
        }
        catch (Exception ex) when (LocalFiles.Expected(ex)) { Alert("无法添加保护路径，请选择本机的普通文件或文件夹。"); }
    }

    private void SaveSettings(Settings updated)
    {
        try { storage.Save(updated); ResetScan(); inspection = null; }
        catch (Exception ex) when (StorageError(ex)) { Alert("设置未能保存，原有保护仍然有效。"); }
        ShowOptions();
    }
}
