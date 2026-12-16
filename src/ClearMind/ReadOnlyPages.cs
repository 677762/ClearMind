using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using ClearMind.Core;
using Microsoft.Win32;
using static ClearMind.Ui;

namespace ClearMind;

public partial class MainWindow
{
    private static Border EmptyTool(string glyph, string title, string description, string button, Action action, string color, string fill)
    {
        var icon = Badge(glyph, color, fill, 60);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var headline = Text(title, 20, bold: true, top: 20);
        headline.TextAlignment = TextAlignment.Center;
        var copy = Text(description, 14, Muted, top: 10);
        copy.TextAlignment = TextAlignment.Center;
        var pick = Gap(ActionButton(button, action, "Primary"), 24);
        pick.HorizontalAlignment = HorizontalAlignment.Center;
        return Card(Gap(Stack(icon, headline, copy, pick), 50, bottom: 50));
    }

    private async void PickFolder()
    {
        if (running != null) return;
        var picker = new OpenFolderDialog { Title = "选择本机文件夹", Multiselect = false };
        if (picker.ShowDialog(this) != true) return;
        var folder = picker.FolderName;
        analysis = await Run("空间分析", "正在统计文件大小。可随时停止，查看部分结果。", (token, progress) => Analyzer.Walk(folder, token, progress));
        ShowAnalysis();
    }

    private void ShowAnalysis()
    {
        Header("空间分析", "按文件大小列出前 20 项。需要处理时，请在资源管理器中自行决定。");
        if (analysis is not { } data)
        {
            Body.Children.Add(EmptyTool("\uE9D2", "选择要分析的文件夹", "只读取名称、大小和修改时间。跳过目录联接和云占位文件。", "选择文件夹", PickFolder, Blue, "#E6F1FD"));
            return;
        }
        Actions.Children.Add(ActionButton("更换文件夹", PickFolder, "Neutral"));
        Body.Children.Add(Card(Stack(Text(data.Folder, 15, bold: true),
            Text($"{(data.Stopped ? "已停止 · 部分结果" : "统计完成")}　　{data.Count:N0} 个文件　　合计 {Size(data.Bytes)}　　跳过 {data.Skipped:N0} 项", 14, Muted, top: 8)), padding: 18));
        if (data.Issues.Count > 0)
            Body.Children.Add(Gap(new Expander
            {
                Header = "查看跳过原因（最多 30 条）",
                Content = Stack(data.Issues.Select(s => Text(s, 13, Muted, top: 6)).ToArray())
            }, 14));
        if (data.Top.Count == 0) Body.Children.Add(Text("没有找到可统计的本机普通文件。", 15, Muted, top: 22));
        int rank = 0;
        foreach (var item in data.Top)
        {
            var name = Text($"{++rank:00}    {Path.GetFileName(item.Path)}", 15, bold: true);
            var size = Text(Size(item.Length), 15, Blue, true);
            var bar = Gap(Bar((double)item.Length / Math.Max(1, data.Top[0].Length), Blue, 5), 10, bottom: 10);
            var locate = ActionButton("在资源管理器中显示", () => Locate(item.Path), "Link");
            var details = Text(item.Path, 13, Muted);
            Body.Children.Add(Card(Stack(Split(name, Gap(size, left: 12)), bar, Split(details, Gap(locate, left: 8)),
                         Text($"最后修改　{item.Modified:yyyy-MM-dd HH:mm:ss}", 12, Muted)), 12, 16));
        }
    }

    private void Locate(string file)
    {
        try
        {
            var path = LocalFiles.Normalize(file);
            using var guard = new LocalFiles.DirectoryGuard(Path.GetDirectoryName(path)!);
            using var handle = LocalFiles.OpenFile(path);
            _ = LocalFiles.Read(handle);
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            { UseShellExecute = false, Arguments = "/select,\"" + path + "\"" });
        }
        catch (Exception ex) when (LocalFiles.Expected(ex)) { Alert($"无法定位。{LocalFiles.Reason(ex)}。"); }
    }

    private void PickFile()
    {
        var picker = new OpenFileDialog { Title = "选择要鉴定的文件", DereferenceLinks = false, Multiselect = false };
        if (picker.ShowDialog(this) == true) InspectFile(picker.FileName);
    }

    private async void InspectFile(string path)
    {
        if (running != null) return;
        inspection = await Run("文件鉴定", "正在读取文件属性…", (token, _) =>
        {
            token.ThrowIfCancellationRequested();
            var result = engine.Inspect(path);
            token.ThrowIfCancellationRequested();
            return result;
        });
        ShowInspection();
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        if (running != null || !AllowDrop) return;
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths)
            InspectFile(paths[0]);
        else Alert("请一次拖入一个普通文件。");
    }

    private void ShowInspection()
    {
        Header("文件鉴定", "可拖入一个文件。仅查看路径和属性，不打开内容，不运行文件。");
        AllowDrop = true;
        Drop -= OnFileDrop;
        Drop += OnFileDrop;
        if (inspection is not { } item)
        {
            Body.Children.Add(EmptyTool("\uE721", "将一个文件拖到这里", "也可以从本机选择文件，查看它的用途与保留建议。", "选择文件", PickFile, Purple, "#F0EBFE"));
            return;
        }
        Actions.Children.Add(ActionButton("选择其他文件", PickFile, "Neutral"));
        var result = item.Verdict;
        var heading = Stack(Text(Path.GetFileName(item.Path), 18, bold: true), Text(item.Path, 13, Muted, top: 6));
        if (item.Metadata is { } details)
        {
            heading.Children.Add(Text($"{Size(details.Length)}　·　最后修改 {details.LastWrite.ToLocalTime():yyyy-MM-dd HH:mm:ss}", 13, Muted, top: 6));
            heading.Children.Add(Gap(ActionButton("在资源管理器中显示", () => Locate(item.Path), "Link"), 10));
        }
        Body.Children.Add(Card(heading));
        Body.Children.Add(Card(Stack(Text(result.Title, 19, Purple, true), Text(result.Purpose, 15, top: 8),
            Text("判断依据", 15, bold: true, top: 20), Text(result.Evidence, 14, Muted, top: 6),
            Text("删除影响", 15, bold: true, top: 20), Text(result.Impact, 14, Muted, top: 6),
            Text(result.Decision, 15, Teal, true, 20)), 16));
    }
}
