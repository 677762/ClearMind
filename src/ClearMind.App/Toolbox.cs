using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static ClearMind.Ui;

namespace ClearMind;

public partial class MainWindow
{
    private void ShowHome()
    {
        Header("工具箱", "选择一项任务。先查看结果，再决定是否处理。");
        Actions.Children.Add(ActionButton("刷新容量", ShowHome, "Neutral"));
        try
        {
            if (Model.IsDemo) Body.Children.Add(DiskCard("C:", 512L << 30, 64L << 30));
            else
            {
                var drive = new DriveInfo(Path.GetPathRoot(Model.Files.Root)!);
                Body.Children.Add(DiskCard(drive.Name[..2], drive.TotalSize, drive.AvailableFreeSpace));
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Body.Children.Add(Card(Text("暂时无法读取本地磁盘容量，稍后可刷新。")));
        }

        var cards = new UniformGrid { Columns = 3 };
        if (Model.IsDemo)
            cards.Children.Add(Tool("\uE74D", "磁盘清理", "使用演示数据练习勾选和核对。", "快速扫描", () => { Go(Page.Clean); Scan(); }, Teal, "#DFF6F0", true));
        else
            cards.Children.Add(Tool("\uE74D", "磁盘清理", "按类别查看 Temp 及子目录的占用，手动选择文件。", "Temp 分类扫描", () => { Go(Page.Clean); ScanTemp(); },
                Teal, "#DFF6F0", true, () => { Go(Page.Clean); Scan(); }));
        cards.Children.Add(Gap(Tool("\uE9D2", "空间分析", "查看大文件夹排行和前 20 个大文件，在资源管理器中定位。", "选择文件夹", () => { Go(Page.Analyze); PickFolder(); }, Blue, "#E6F1FD"), left: 5, right: 5));
        cards.Children.Add(Tool("\uE721", "文件鉴定", "了解单个文件的可能用途、判断依据和删除影响。", "选择文件", () => { Go(Page.Inspect); PickFile(); }, Purple, "#F0EBFE"));
        Body.Children.Add(Gap(cards, 22, left: -5, right: -5));
        Body.Children.Add(Gap(Row(Gap(Badge("\uE72E", Muted, "Transparent", 28), right: 3),
            Text(Model.IsDemo ? "演示数据仅供体验，无法删除文件。" : "文件信息仅在本机处理，无需登录或联网。", 13, Muted)), 20));
    }

    internal static Border DiskCard(string name, long total, long free)
    {
        if (total <= 0 || free < 0 || free > total) throw new IOException();
        var used = total - free;
        var fraction = (double)used / total;
        var caption = Row(Gap(Badge("\uEDA2", size: 40), right: 12), Text($"本地磁盘  ({name})", 18, bold: true));
        var available = Row(Text("可用  ", 14, Muted), Text(Size(free), 24, Teal, true), Text($"   /   {Size(total)}", 15, Muted));
        return Card(Stack(
            Split(caption, available),
            Gap(Bar(fraction, height: 12), 23, bottom: 16),
            Split(Text($"已用 {Size(used)}   ·   {fraction:P0}", 14, Muted), Text("扫描不会删除文件", 14, Teal))), padding: 26);
    }

    private static Border Tool(string glyph, string title, string desc, string label, Action action,
                               string color, string fill, bool primary = false, Action? quick = null)
    {
        var details = Text(desc, 14, Muted, top: 10);
        details.LineHeight = 23;
        var panel = new DockPanel();
        var button = Gap(ActionButton(label, action, primary ? "Primary" : ""), 24);
        var actions = Stack(button);
        if (quick != null)
        {
            var secondary = Gap(ActionButton("快速扫描", quick, "Link"), 4);
            secondary.ToolTip = "只检查第一层的旧临时文件和崩溃转储";
            actions.Children.Add(secondary);
        }
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        panel.Children.Add(Stack(Badge(glyph, color, fill, 48), Text(title, 19, bold: true, top: 18), details));
        return Gap(Card(panel), left: 5, right: 5);
    }
}
