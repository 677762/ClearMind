using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClearMind.Core;
using static ClearMind.Ui;

namespace ClearMind;

public partial class MainWindow
{
    private readonly List<Action> updateChecks = [];
    private bool reviewing;
    private Report? report;
    private string? historyWarning;

    private void ShowClean()
    {
        updateChecks.Clear();
        if (report != null) { ShowReport(report); return; }
        Header("磁盘清理", settingsError ? "无法读取保护设置，清理已暂停。请前往设置检查。" :
            scan == null ? "只检查当前用户的两个目录，不扫描子目录。" :
            $"已检查 {scan.Examined:N0} 个文件，发现 {scan.Items.Count:N0} 个候选，共 {Size(scan.Items.Sum(x => x.Metadata.Length))}。");
        var start = ActionButton(scan == null ? "开始扫描" : "重新扫描", Scan, scan == null ? "Primary" : "Neutral");
        start.IsEnabled = !settingsError;
        Actions.Children.Add(start);
        if (previewOnly) Body.Children.Add(Gap(Text("只读预览模式　·　如需处理文件，请正常启动程序。", 14, Teal, true), bottom: 14));
        foreach (var rule in Catalog.Rules)
            Body.Children.Add(Category(rule, scan?.Items.Where(e => e.Rule == rule).ToArray() ?? []));
        if (scan == null)
        {
            Body.Children.Add(Text("扫描只读取文件属性。所有候选默认不选，清理前还需单独确认。", 14, Muted, top: 6));
            return;
        }
        if (scan.Items.Count == 0) Body.Children.Add(Text("本次没有符合条件的文件。可在空间分析中查看大文件。", 14, Teal, true, 4));
        foreach (var issue in scan.Issues) Body.Children.Add(Text(issue, 13, Muted, top: 6));
        if (previewOnly) return;
        var selected = Text("", 15, bold: true);
        var clear = ActionButton("取消选择", () => { chosen.Clear(); UpdateSelection(); }, "Neutral");
        var confirm = ActionButton("核对并清理", Review, "Primary", 12);
        Footer.Children.Add(Card(Split(selected, Row(clear, confirm)), 14, 16));
        updateChecks.Add(() =>
        {
            clear.IsEnabled = confirm.IsEnabled = chosen.Count > 0 && !reviewing;
            selected.Text = $"已选 {chosen.Count:N0} 个文件，共 {Size(chosen.Sum(x => x.Metadata.Length))}";
        });
        UpdateSelection();
    }

    private Border Category(Rule rule, Entry[] items)
    {
        var group = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = items.Length > 0 && !previewOnly,
            Content = Gap(Text(rule.Title, 17, bold: true), left: 6),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var details = Stack();
        var caption = Text("", 14, Teal, true);
        var title = Row(group);
        if (scan != null) title.Children.Add(Gap(Text($"{items.Length} 个文件，{Size(items.Sum(i => i.Metadata.Length))}", 14, Muted), left: 18));
        var content = Stack(Split(title, caption), Text($"{rule.Location}　·　最后修改已满 {rule.Days} 天", 13, Muted, top: 11),
            Text(rule.Impact, 14, Muted, top: 8));
        var card = Gap(Card(content, padding: 20), bottom: 14);
        if (items.Length == 0) return card;
        group.Click += (_, _) =>
        {
            if (items.All(chosen.Contains)) chosen.ExceptWith(items);
            else chosen.UnionWith(items);
            UpdateSelection();
        };
        var panel = new Expander { Header = "查看文件", Content = details, Foreground = Paint(Blue), FontWeight = FontWeights.SemiBold };
        var rows = new List<(Entry item, CheckBox check)>();
        void RenderMore()
        {
            var end = Math.Min(rows.Count + 50, items.Length);
            for (int n = rows.Count; n < end; n++)
            {
                var item = items[n];
                var check = new CheckBox
                {
                    IsChecked = chosen.Contains(item),
                    IsEnabled = !previewOnly,
                    Content = Text(Path.GetFileName(item.Path), 14, bold: true),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                check.Click += (_, _) =>
                {
                    if (check.IsChecked == true) chosen.Add(item); else chosen.Remove(item);
                    UpdateSelection();
                };
                var info = Stack(Split(check, Text(Size(item.Metadata.Length), 14, Teal, true)),
                    Text(item.Path, 13, Muted, top: 6),
                    Text($"最后修改 {item.Metadata.LastWrite.ToLocalTime():yyyy-MM-dd HH:mm:ss}　·　{rule.Extension}，已满 {rule.Days} 天", 13, Muted, top: 5),
                    Text(rule.Impact, 13, Muted, top: 5));
                details.Children.Add(Card(info, 10, 14));
                rows.Add((item, check));
            }
            if (end < items.Length)
            {
                var more = Gap(ActionButton($"继续查看（剩余 {items.Length - end}）", () =>
                {
                    details.Children.RemoveAt(details.Children.Count - 1);
                    RenderMore();
                }, "Link"), 10);
                details.Children.Add(more);
            }
        }
        panel.Expanded += (_, _) => { if (rows.Count == 0) RenderMore(); };
        content.Children.Add(Gap(panel, 14));
        updateChecks.Add(() =>
        {
            int count = items.Count(chosen.Contains);
            group.IsChecked = count == 0 ? false : count == items.Length ? true : null;
            card.BorderBrush = Paint(count > 0 ? Teal : "#D6E2E8");
            caption.Text = previewOnly ? "只读" : $"已选 {count} 个";
            foreach (var (item, check) in rows) check.IsChecked = chosen.Contains(item);
        });
        return card;
    }

    private void UpdateSelection() { foreach (var refresh in updateChecks) refresh(); }

    private async void Review()
    {
        if (reviewing || running != null || previewOnly || scan == null || chosen.Count == 0) return;
        reviewing = true;
        try
        {
            var batch = engine.Freeze(scan, chosen);
            var dialog = new ReviewDialog(batch, scan.Items.Count - batch.Items.Count) { Owner = this };
            if (dialog.ShowDialog() != true) { engine.Discard(batch); return; }

            report = await Run("正在清理", "逐项复核后永久删除。停止后不再处理下一项。",
                (token, progress) => engine.Execute(batch, token, progress));
            ResetScan();
            if (report != null)
            {
                try { storage.Append(report.Summary); }
                catch (Exception ex) when (StorageError(ex)) { historyWarning = "清理已结束，但本次汇总未能保存。"; }
            }
            ShowClean();
        }
        catch (InvalidOperationException)
        {
            ResetScan();
            ShowClean();
            Alert("这份清单已失效，请重新扫描。");
        }
        finally { reviewing = false; }
    }

    private void ShowReport(Report result)
    {
        var r = result.Summary;
        Header("清理结果", $"本次选中 {r.Selected} 个文件，共 {Size(result.SelectedBytes)}。重试前请重新扫描并确认。");
        Actions.Children.Add(ActionButton("重新扫描", Scan, "Primary"));
        Body.Children.Add(Card(Stack(Text($"成功 {r.Succeeded}　　跳过 {r.Skipped}　　失败 {r.Failed}　　未处理 {r.Pending}", 18, bold: true),
            Text($"已删除文件共 {Size(r.Deleted)}", 18, Teal, true, 22),
            Text("磁盘可用空间" + Delta(r.FreeChange), 16, bold: true, top: 12),
            Text("磁盘实测变化还会受到其他程序读写的影响。", 13, Muted, top: 7))));
        if (historyWarning != null) Body.Children.Add(Text(historyWarning, 14, "#AC432C", top: 12));
        if (result.Issues.Count > 0)
        {
            var reasons = new StackPanel();
            var panel = new Expander { Header = $"查看跳过和失败的原因（{result.Issues.Count}）", Content = reasons };
            panel.Expanded += (_, _) =>
            {
                if (reasons.Children.Count == 0)
                    foreach (var item in result.Issues) reasons.Children.Add(Text(item, 14, Muted, top: 10));
            };
            Body.Children.Add(Card(panel, 16));
        }
    }

    private static string Delta(long? delta) => delta switch
    {
        null => "无法测量",
        0 => "无变化",
        > 0 => $"增加 {Size(delta.Value)}",
        _ => $"减少 {Size(-delta.Value)}"
    };
}

internal sealed class ReviewDialog : Window
{
    internal readonly Button CancelAction;
    internal readonly Button Approve;

    internal ReviewDialog(Batch batch, int retained)
    {
        Title = "核对清理清单";
        Style = (Style)Application.Current.FindResource(typeof(Window));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        int count = batch.Items.Count;
        var list = Stack(Text($"确认永久删除 {count} 个文件？", 21, bold: true));
        foreach (var group in batch.Items.GroupBy(e => e.Rule))
            list.Children.Add(Text($"{group.Key.Title}　{group.Count()} 个，共 {Size(group.Sum(i => i.Metadata.Length))}", 15, bold: true, top: 14));
        list.Children.Add(Text($"未选的 {retained} 个候选文件将保留。", 14, Muted, top: 9));
        list.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = Paint("#FFF0E7"),
            Padding = new Thickness(14),
            Margin = new Thickness(0, 18, 0, 6),
            Child = Text("不经过回收站，净空无法恢复这些文件。", 14, "#A43F20", true)
        });
        var back = Gap(ActionButton("返回清单，逐项核对路径和大小", () => DialogResult = false, "Link"), 8);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        list.Children.Add(back);
        CancelAction = ActionButton("取消", () => DialogResult = false, "Neutral");
        CancelAction.MinWidth = 100;
        CancelAction.IsCancel = true;
        Approve = ActionButton($"永久删除 {count} 项", () => DialogResult = true, "Danger", 12);
        var row = Gap(Row(CancelAction, Approve), 22);
        row.HorizontalAlignment = HorizontalAlignment.Right;
        list.Children.Add(row);
        Content = Gap(list, 24, 28, 28, 26);
        FocusManager.SetFocusedElement(this, CancelAction);
        ContentRendered += (_, _) => CancelAction.Focus();
    }
}
