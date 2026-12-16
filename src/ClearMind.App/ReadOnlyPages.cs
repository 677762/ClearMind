using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using ClearMind.Core;
using Microsoft.Win32;
using static ClearMind.Ui;

namespace ClearMind;

public partial class MainWindow
{
    private bool listFiles;
    private int folderPage;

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

    private void PickFolder()
    {
        if (running != null) return;
        if (Model.IsDemo) { AnalyzeFolder(@"D:\Downloads"); return; }
        var picker = new OpenFolderDialog { Title = "选择本机文件夹", Multiselect = false, AddToRecent = false };
        if (picker.ShowDialog(this) == true) AnalyzeFolder(picker.FolderName);
    }

    internal async void AnalyzeFolder(string folder)
    {
        if (running != null) return;
        Model.Analysis = await Run("空间分析", "正在统计文件大小。可随时停止，查看部分结果。",
            (token, progress) => Model.Files.Analyze(folder, token, progress));
        listFiles = Model.Analysis?.Folders.Count == 0;
        folderPage = 0;
        ShowAnalysis();
    }

    private void ShowAnalysis()
    {
        Header("空间分析", "只读统计一级文件夹和最大的 20 个文件。需要处理时，请在资源管理器中自行决定。");
        if (Model.Analysis is not { } data)
        {
            Body.Children.Add(EmptyTool("\uE9D2", "选择要分析的文件夹", "只读取名称、大小和修改时间。跳过目录联接和仅在线的云文件。", "选择文件夹", PickFolder, Blue, "#E6F1FD"));
            return;
        }
        Actions.Children.Add(ActionButton("更换文件夹", PickFolder, "Neutral"));
        var summary = Stack(Text(data.Folder, 15, bold: true),
            Text($"{(data.Stopped ? "未完成 · 已停止" : "分析完成")}　　{data.Count:N0} 个文件　　合计 {Size(data.Bytes)}　　跳过 {data.Skipped:N0} 项",
                 14, data.Stopped ? "#934619" : Muted, top: 8));
        if (data.Skipped > 0)
        {
            var r = data.Reasons;
            summary.Children.Add(Gap(new Expander
            {
                Header = $"无权访问 {r.Denied:N0}　仅在线 {r.Online:N0}　链接 {r.Links:N0}　其他 {r.Other:N0}　·　查看前 30 项",
                Content = Stack(data.Issues.Select(s => Text(s, 13, Muted, top: 6)).ToArray())
            }, 10));
        }
        Body.Children.Add(Card(summary, padding: 17));
        var buttons = Row(
            ActionButton($"大文件夹（{data.Folders.Count:N0}）", () => { listFiles = false; ShowAnalysis(); }, listFiles ? "Neutral" : "Primary"),
            ActionButton("大文件 Top 20", () => { listFiles = true; ShowAnalysis(); }, listFiles ? "Primary" : "Neutral", 8));
        Body.Children.Add(Gap(buttons, 16, bottom: 4));
        if (listFiles)
        {
            if (data.Top.Count == 0) Body.Children.Add(Text("没有找到可统计的本机普通文件。", 15, Muted, top: 22));
            int rank = 0;
            foreach (var item in data.Top)
                Body.Children.Add(RankRow(++rank, item.Path, item.Length, data.Top[0].Length, false,
                    $"最后修改 {item.Modified:yyyy-MM-dd HH:mm:ss}"));
        }
        else
        {
            const int pageSize = 25;
            var count = data.Folders.Count;
            if (count == 0) Body.Children.Add(Text("这里没有可统计的子文件夹。可切换到“大文件 Top 20”。", 15, Muted, top: 22));
            int start = folderPage * pageSize;
            for (int i = start; i < Math.Min(count, start + pageSize); i++)
            {
                var item = data.Folders[i];
                Body.Children.Add(RankRow(i + 1, item.Path, item.Length, data.Folders[0].Length, true, $"{item.Count:N0} 个文件"));
            }
            if (count > pageSize)
            {
                var prev = ActionButton("上一页", () => { folderPage--; ShowAnalysis(); }, "Neutral");
                var next = ActionButton("下一页", () => { folderPage++; ShowAnalysis(); }, "Neutral", 10);
                prev.IsEnabled = start > 0;
                next.IsEnabled = start + pageSize < count;
                Footer.Children.Add(Gap(Split(Text($"第 {folderPage + 1} / {(count + pageSize - 1) / pageSize} 页", 14, Muted), Row(prev, next)), 12));
            }
        }
    }

    private Border RankRow(int rank, string path, long length, long max, bool folder, string detail)
    {
        var name = Text($"{rank:00}   {Path.GetFileName(path)}", 15, bold: true);
        var size = Text(Size(length), 16, Blue, true);
        var bar = Gap(Bar((double)length / Math.Max(1, max), Blue, 5), 10, bottom: 6);
        var locate = ActionButton("在资源管理器中显示", () => Locate(path, folder), "Link");
        locate.IsEnabled = !Model.IsDemo;
        var tools = Row(locate);
        if (!folder) tools.Children.Add(ActionButton("鉴定此文件", () => { Go(Page.Inspect); InspectFile(path); }, "Link", 6));
        var description = folder ? detail : path + Environment.NewLine + detail;
        return Card(Stack(Split(name, Gap(size, left: 12)), bar, Split(Text(description, 13, Muted), Gap(tools, left: 10))), 10, 14);
    }

    private void Locate(string file, bool folder = false)
    {
        if (Model.IsDemo) return;
        try
        {
            var path = LocalFiles.Normalize(file);
            using var guard = new LocalFiles.DirectoryGuard(folder ? path : Path.GetDirectoryName(path)!);
            using var handle = folder ? null : LocalFiles.OpenFile(path);
            if (handle != null) _ = LocalFiles.Read(handle);
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            { UseShellExecute = false, Arguments = "/select,\"" + path + "\"" });
        }
        catch (Exception ex) when (LocalFiles.Expected(ex)) { Alert($"无法定位。{LocalFiles.Reason(ex)}。"); }
    }

    private void PickFile()
    {
        if (Model.IsDemo) { InspectFile(@"D:\Downloads\Win11_x64.iso"); return; }
        var picker = new OpenFileDialog { Title = "选择要鉴定的文件", DereferenceLinks = false, Multiselect = false, AddToRecent = false };
        if (picker.ShowDialog(this) == true) InspectFile(picker.FileName);
    }

    internal async void InspectFile(string path)
    {
        if (running != null) return;
        Model.Inspection = await Run("文件鉴定", "正在读取文件属性…", (token, _) =>
        {
            token.ThrowIfCancellationRequested();
            var result = Model.Files.Inspect(path);
            token.ThrowIfCancellationRequested();
            return result;
        });
        ShowInspection();
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        if (running != null || !AllowDrop) return;
        e.Handled = true;
        HandleDrop(e.Data);
    }

    internal void HandleDrop(IDataObject data)
    {
        if (running != null || !AllowDrop) return;
        if (data.GetData(DataFormats.FileDrop, false) is string[] { Length: 1 } paths) InspectFile(paths[0]);
        else Alert("请一次拖入一个普通文件。");
    }

    private void ShowInspection()
    {
        Header("文件鉴定", "可拖入一个文件。仅查看路径和属性，不读取内容，不运行文件。");
        AllowDrop = true;
        Drop -= OnFileDrop;
        Drop += OnFileDrop;
        if (Model.Inspection is not { } item)
        {
            Body.Children.Add(EmptyTool("\uE721", "将一个文件拖到这里", "也可以从本机选择文件，查看它的用途与保留建议。", "选择文件", PickFile, Purple, "#F0EBFE"));
            return;
        }
        Actions.Children.Add(ActionButton("选择其他文件", PickFile, "Neutral"));
        if (item.IsDirectory)
        {
            Body.Children.Add(EmptyTool("\uE9D2", "这是一个文件夹，请改用空间分析", item.Path,
                "分析此文件夹", () => { Go(Page.Analyze); AnalyzeFolder(item.Path); }, Blue, "#E6F1FD"));
            return;
        }
        var result = item.Verdict;
        var heading = Stack(Text(Path.GetFileName(item.Path), 18, bold: true), Text(item.Path, 13, Muted, top: 6));
        if (item.Metadata is { } details)
        {
            heading.Children.Add(Text($"{Size(details.Length)}　·　实际占用 {Size(details.Allocated)}　·　最后修改 {details.LastWrite.ToLocalTime():yyyy-MM-dd HH:mm:ss}", 13, Muted, top: 6));
            var locate = ActionButton("在资源管理器中显示", () => Locate(item.Path), "Link");
            locate.IsEnabled = !Model.IsDemo;
            Body.Children.Add(Card(Split(heading, Gap(locate, left: 12)), padding: 18));
        }
        else Body.Children.Add(Card(heading, padding: 18));
        if (item.TempRule is { } temp)
            Body.Children.Add(Card(Stack(Text("Temp 分类扫描 · " + RiskLabel(temp.Level), 16, temp.Level == Risk.Manual ? Teal : Warning, true),
                Text(temp.Title + "　" + temp.Impact, 14, Muted, top: 6)), 12, 16));
        var label = item.TempRule != null ? (result.Eligible ? "快速扫描可选" : "快速扫描不可选") :
            result.Eligible ? "符合清理候选条件" : "不可在净空中清理";
        Body.Children.Add(Card(Stack(
            Split(Text($"{result.Kind} · {result.Title}", 18, Purple, true), Gap(Text(label, 14, Teal, true), left: 12)),
            Text(result.Purpose, 15, top: 10),
            Text("判断依据", 15, bold: true, top: 16), Text(item.TempRule == null ? result.Evidence : result.Evidence.Replace("此类文件不纳入清理。", "此类文件不纳入快速扫描。"), 14, Muted, top: 5),
            Text("删除影响", 15, bold: true, top: 16), Text(result.Impact, 14, Muted, top: 5),
            Text(result.Decision, 15, Teal, true, 16),
            Text($"规则版本　{Catalog.Version}", 13, Muted, top: 14)), 14, 20));
    }
}
