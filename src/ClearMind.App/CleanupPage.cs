using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using ClearMind.Core;
using static ClearMind.Ui;

namespace ClearMind;

public partial class MainWindow
{
    private readonly List<Action> updateChecks = [];
    private string? historyWarning;
    private bool refreshing;

    private void ShowClean()
    {
        updateChecks.Clear();
        if (Model.Report != null) { ShowReport(Model.Report); return; }
        var scan = Model.Scan;
        if (scan is { IsTemp: true }) { ShowTempGroups(scan); return; }
        Header("磁盘清理", settingsError ? "无法读取本地设置，清理已暂停。请前往设置检查。" :
            scan == null ? "Temp 分类扫描包含子目录。快速扫描只检查下面两类过期文件。" :
            $"发现 {scan.Items.Count:N0} 个候选，实际占用 {Size(scan.Items.Sum(x => x.Metadata.Allocated))}。另有 {scan.Skipped:N0} 个文件不可勾选。");
        var start = ActionButton(scan == null ? "快速扫描" : "重新扫描", Scan, "Neutral");
        start.IsEnabled = !settingsError;
        Actions.Children.Add(start);
        if (!Model.IsDemo)
        {
            var full = ActionButton("Temp 分类扫描", ScanTemp, "Primary", 8);
            full.IsEnabled = !settingsError;
            Actions.Children.Add(full);
            if (scan != null)
                Body.Children.Add(Gap(Text("当前为快速扫描。点右上角“Temp 分类扫描”查看子目录、安装包、缓存等全部分类。", 14, Teal, true), bottom: 12));
        }
        if (Model.PreviewOnly || Model.IsDemo)
            Body.Children.Add(Gap(Text(Model.IsDemo ? "演示数据 · 可以核对和取消，无法执行删除。" : "只读预览 · 无法勾选或删除文件。", 14, Teal, true), bottom: 14));
        foreach (var rule in Catalog.Rules)
            Body.Children.Add(Category(rule, scan?.Items.Where(e => e.Rule == rule).ToArray() ?? [],
                scan?.Rejected.Where(r => r.Group == rule).Select(r => r.File).ToArray() ?? []));
        if (scan == null)
        {
            Body.Children.Add(Text("扫描只读取文件属性。所有候选默认不选，清理前还需单独确认。", 14, Muted, top: 6));
            return;
        }
        if (scan.Items.Count == 0) Body.Children.Add(Text("本次没有符合条件的文件。可在空间分析中查看大文件。", 14, Teal, true, 4));
        foreach (var issue in scan.Issues) Body.Children.Add(Text(issue, 13, Muted, top: 6));
        SelectionFooter();
    }

    private void SelectionFooter()
    {
        if (Model.PreviewOnly) return;
        var selected = Text("", 15, bold: true);
        var clear = ActionButton("取消选择", () => { Model.Chosen.Clear(); UpdateSelection(); }, "Neutral");
        var confirm = ActionButton("核对并清理", Review, "Primary", 12);
        Footer.Children.Add(Card(Split(selected, Row(clear, confirm)), 14, 16));
        updateChecks.Add(() =>
        {
            clear.IsEnabled = confirm.IsEnabled = Model.CanReview;
            int warnings = Model.Chosen.Count(e => e.Rule.Level == Risk.Caution);
            selected.Text = $"已选 {Model.Chosen.Count:N0} 个文件 · 占用 {Size(Model.SelectedBytes)}" +
                (warnings == 0 ? "" : $"\n含 {warnings:N0} 个不建议删除项，需单独确认");
            selected.Foreground = Paint(warnings == 0 ? Ink : Warning);
        });
        UpdateSelection();
    }

    private Border Category(Rule rule, Entry[] items, Inspection[] rejected)
    {
        var chosen = Model.Chosen;
        var group = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = items.Length > 0 && !Model.PreviewOnly,
            Content = Gap(Text(rule.Title, 17, bold: true), left: 6),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var caption = Text("", 14, Teal, true);
        bool classified = rule.Level != Risk.Quick;
        bool forbidden = rule.Level == Risk.Blocked;
        var accent = rule.Level == Risk.Caution ? Warning : forbidden ? Muted : Teal;
        if (classified) group.Content = Gap(Text(rule.Title, 15, bold: true), left: 5);
        var size = Text("", 15, accent, true);
        var title = Stack(Split(group, Row(Gap(caption, left: 6), Gap(size, left: classified ? 16 : 0))));
        var content = Stack(title);
        if (classified)
        {
            int count = items.Length + rejected.Length;
            long bytes = items.Sum(i => i.Metadata.Allocated) + rejected.Sum(i => i.Metadata?.Allocated ?? 0);
            int unknown = rejected.Count(i => i.Metadata == null);
            var value = count == unknown ? "未计量" : Size(bytes);
            size.Text = value;
            string note = unknown > 0 && count != unknown ? $"另有 {unknown:N0} 项未计量。" : "";
            content.Children.Add(Text(rule.Impact + note, 13, Muted, top: 4));
        }
        else
        {
            if (Model.Scan != null)
                title.Children.Add(Text($"{items.Length:N0} 个候选，{Size(items.Sum(i => i.Metadata.Allocated))}", 14, Muted, top: 7));
            content.Children.Add(Text($"{rule.Location}　·　最后修改已满 {rule.Days} 天", 13, Muted, top: 8));
            content.Children.Add(Text(rule.Impact + rule.Suggestion, 14, Muted, top: 7));
        }
        var card = Gap(Card(content, padding: classified ? 12 : 18), bottom: classified ? 9 : 12);
        if (Model.Scan == null) return card;
        AutomationProperties.SetName(group, rule.Title);
        void GroupChanged(object sender, RoutedEventArgs e)
        {
            if (refreshing || !group.IsEnabled || Model.Reviewing) return;
            if (group.IsChecked == true) chosen.UnionWith(items); else chosen.ExceptWith(items);
            UpdateSelection();
        }
        group.Checked += GroupChanged;
        group.Unchecked += GroupChanged;
        var rows = new List<(Entry item, CheckBox check)>();
        if (items.Length > 0)
            content.Children.Add(FileList($"查看候选文件（{items.Length:N0}）", items.Length, n =>
            {
                var item = items[n];
                var check = new CheckBox
                {
                    IsChecked = chosen.Contains(item), IsEnabled = !Model.PreviewOnly,
                    Content = Text(Path.GetFileName(item.Path), 14, bold: true),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                AutomationProperties.SetName(check, Path.GetFileName(item.Path));
                void FileChanged(object sender, RoutedEventArgs e)
                {
                    if (refreshing || !check.IsEnabled || Model.Reviewing) return;
                    if (check.IsChecked == true) chosen.Add(item); else chosen.Remove(item);
                    UpdateSelection();
                }
                check.Checked += FileChanged;
                check.Unchecked += FileChanged;
                rows.Add((item, check));
                return FileCard(check, item.Path, item.Metadata, item.Verdict, item.Rule.Level);
            }, "Candidates-" + (classified ? rule.Title : rule.Folder)));
        if (rejected.Length > 0)
            content.Children.Add(FileList($"不可勾选（{rejected.Length:N0}） · 查看原因", rejected.Length, n =>
            {
                var item = rejected[n];
                var check = new CheckBox { IsEnabled = false, IsChecked = false,
                    Content = Text(Path.GetFileName(item.Path), 14, bold: true), VerticalContentAlignment = VerticalAlignment.Center };
                return FileCard(check, item.Path, item.Metadata, item.Verdict, Risk.Blocked);
            }));
        updateChecks.Add(() =>
        {
            int count = items.Count(chosen.Contains);
            group.IsChecked = count == 0 ? false : count == items.Length ? true : null;
            card.BorderBrush = Paint(count > 0 ? accent : "#D6E2E8");
            caption.Foreground = Paint(accent);
            caption.Text = forbidden ? "不可选" : Model.PreviewOnly ? "只读" : $"已选 {count:N0} 个";
            foreach (var (item, check) in rows) check.IsChecked = chosen.Contains(item);
        });
        return card;
    }

    private static Border FileCard(CheckBox check, string path, Stamp? metadata, Verdict result, Risk risk)
    {
        var info = Stack(Split(check, Gap(Text(metadata is { } m ? $"占用 {Size(m.Allocated)}" : "无法测量", 14, Teal, true), left: 8)),
            Text(path, 13, Muted, top: 6));
        if (metadata is { } details)
            info.Children.Add(Text($"文件大小 {Size(details.Length)}　·　最后修改 {details.LastWrite.ToLocalTime():yyyy-MM-dd HH:mm:ss}", 13, Muted, top: 5));
        info.Children.Add(Text(result.Eligible ? result.Evidence : $"不可勾选 · {result.Reason}", 13, result.Eligible && risk != Risk.Caution ? Teal : Warning, true, 6));
        info.Children.Add(Text(result.Decision, 13, Muted, top: 5));
        return Card(info, 10, 14);
    }

    private static Expander FileList(string label, int total, Func<int, UIElement> render, string? id = null)
    {
        var details = Stack();
        int current = 0;
        var panel = new Expander { Header = label, Content = details, Foreground = Paint(Blue), FontWeight = FontWeights.SemiBold };
        if (id != null) AutomationProperties.SetAutomationId(panel, id);
        void RenderMore()
        {
            int end = Math.Min(current + 30, total);
            while (current < end) details.Children.Add(render(current++));
            if (current < total) details.Children.Add(Gap(ActionButton($"继续查看（剩余 {total - current:N0}）", () =>
            {
                details.Children.RemoveAt(details.Children.Count - 1);
                RenderMore();
            }, "Link"), 10));
        }
        panel.Expanded += (_, _) => { if (current == 0) RenderMore(); };
        return Gap(panel, 8);
    }

    private void UpdateSelection()
    {
        if (refreshing) return;
        refreshing = true;
        try { foreach (var refresh in updateChecks) refresh(); }
        finally { refreshing = false; }
    }

    private async void Review()
    {
        if (running != null || !Model.CanReview) return;
        Batch? batch = null;
        try
        {
            batch = Model.PrepareReview();
            UpdateSelection();
#if EXECUTION
            if (batch.NeedsRiskReview)
            {
                var warning = new RiskDialog(batch) { Owner = this };
                if (warning.ShowDialog() != true || !warning.Acknowledged) return;
                Model.AcknowledgeRisk(batch);
            }
#endif
            var dialog = new ReviewDialog(batch, Model.IsDemo) { Owner = this };
            if (dialog.ShowDialog() != true || !dialog.Confirmed) return;
#if EXECUTION
            Model.Confirm(batch);
            Model.Report = await Run("正在清理", "逐项复核后永久删除。停止后不再处理下一项。",
                (token, progress) => Model.Execute(batch, token, progress));
            Model.ResetScan();
            if (Model.Report != null)
            {
                try { storage.Append(Model.Report.Summary); }
                catch (Exception ex) when (StorageError(ex)) { historyWarning = "清理已结束，但本次汇总未能保存。"; }
            }
            ShowClean();
#else
            await Task.CompletedTask;
#endif
        }
        catch (InvalidOperationException)
        {
            Model.ResetScan();
            ShowClean();
            Alert("这份清单已失效，请重新扫描。");
        }
        finally
        {
            if (batch != null) Model.EndReview(batch);
            UpdateSelection();
        }
    }
}
