using System.Runtime.InteropServices;
using System.Windows;
using ClearMind.Core;
using static ClearMind.Ui;

namespace ClearMind;

public partial class MainWindow
{
    private void ShowReport(Report result)
    {
        var r = result.Summary;
        Header("清理结果", $"已选 {r.Selected:N0} 个文件，实际占用 {Size(result.SelectedBytes)}。另有 {result.Retained:N0} 个候选未选。");
        var copy = ActionButton("复制报告", () => CopyReport(result), "Neutral");
        copy.ToolTip = "包含跳过和失败的文件路径，请留意剪贴板隐私。";
        Actions.Children.Add(copy);
        Actions.Children.Add(ActionButton("重新扫描", Rescan, "Primary", 10));
        Body.Children.Add(Card(Stack(Text(Counts(r), 18, bold: true),
            Text($"已删除文件实际占用 {Size(r.Deleted)}", 18, Teal, true, 22),
            Text("磁盘可用空间" + Delta(r.FreeChange), 16, bold: true, top: 12),
            Text("磁盘实测变化还会受到其他程序写入的影响。重试前请重新扫描并确认。", 13, Muted, top: 7))));
        if (historyWarning != null) Body.Children.Add(Text(historyWarning, 14, "#AC432C", top: 12));
        if (result.Issues.Count > 0)
        {
            Body.Children.Add(Card(FileList($"查看跳过和失败的原因（{result.Issues.Count:N0}）", result.Issues.Count,
                i => Text(result.Issues[i], 14, Muted, top: 10)), 16));
            Body.Children.Add(Text("复制报告会包含以下明细中的路径。文件明细只在本次窗口内保留。", 13, Muted, top: 10));
        }
    }

    private static string Counts(Summary r) => $"成功 {r.Succeeded:N0}　　跳过 {r.Skipped:N0}　　失败 {r.Failed:N0}　　未处理 {r.Pending:N0}";

    internal static string ReportText(Report result)
    {
        var r = result.Summary;
        return string.Join(Environment.NewLine, new[]
        {
            $"净空 ClearMind　{r.Time:yyyy-MM-dd HH:mm:ss zzz}　规则 v{r.Rules}",
            $"选中 {r.Selected:N0} 个，实际占用 {Size(result.SelectedBytes)}。另有 {result.Retained:N0} 个候选未选。",
            Counts(r), $"已删除文件实际占用 {Size(r.Deleted)}", "磁盘可用空间" + Delta(r.FreeChange),
            "磁盘实测变化还会受到其他程序写入的影响。"
        }.Concat(result.Issues));
    }

    private void CopyReport(Report result)
    {
        try
        {
            var data = new DataObject();
            data.SetText(ReportText(result));
            data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]));
            data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(data, true);
            Model.Subtitle = "报告已复制。分享前请检查明细中是否含有私人路径。";
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or IOException)
        {
            Alert("剪贴板暂时不可用，请稍后重试。");
        }
    }

    internal static string Delta(long? delta) => delta switch
    {
        null => "无法测量",
        0 => "无变化",
        > 0 => $"增加 {Size(delta.Value)}",
        _ => $"减少 {Size(-delta.Value)}"
    };
}
