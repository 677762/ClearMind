using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ClearMind.Core;
using static ClearMind.Ui;

namespace ClearMind;

public partial class MainWindow
{
    internal const string Warning = "#9A4716";
    internal static string RiskLabel(Risk risk) => risk switch
    {
        Risk.Manual => "可手选", Risk.Caution => "不建议删除", Risk.Blocked => "禁止清理", _ => "快速扫描"
    };

    private void ShowTempGroups(ScanResult scan)
    {
        int unknown = scan.Rejected.Count(r => r.File.Metadata == null);
        Header("Temp 分类", $"含子目录 · 已测 {Size(scan.MeasuredBytes)} · {scan.Examined:N0} 项" +
            (unknown > 0 ? $"，其中 {unknown:N0} 项未计量" : ""));
        Actions.Children.Add(ActionButton("快速扫描", Scan, "Neutral"));
        Actions.Children.Add(ActionButton("重新扫描", ScanTemp, "Primary", 8));

        var filters = new UniformGrid { Columns = 4 };
        var panels = new Dictionary<Risk, StackPanel>();
        var buttons = new Dictionary<Risk, Button>();
        void Filter(Risk? filter)
        {
            foreach (var (key, panel) in panels)
                panel.Visibility = filter == null || filter == key ? Visibility.Visible : Visibility.Collapsed;
            foreach (var (key, button) in buttons)
            {
                bool active = key == (filter ?? Risk.Quick);
                button.Style = (Style)Application.Current.FindResource(active ? "Primary" : "Neutral");
                AutomationProperties.SetItemStatus(button, active ? "已显示" : "");
            }
            Scroller.ScrollToTop();
        }
        void AddFilter(Risk? level, string title, long bytes)
        {
            var button = ActionButton(title + Environment.NewLine + Size(bytes), () => Filter(level), "Neutral");
            button.Margin = new Thickness(0, 0, 6, 0);
            button.Padding = new Thickness(4, 8, 4, 8);
            AutomationProperties.SetName(button, title + " " + Size(bytes));
            buttons.Add(level ?? Risk.Quick, button);
            filters.Children.Add(button);
        }
        AddFilter(null, "全部", scan.MeasuredBytes);
        FilterBar.Children.Add(filters);
        FilterBar.Children.Add(Gap(Text(Model.PreviewOnly ? "只读预览 · 不能勾选或删除。"
            : "可按类勾选或展开逐项选择，切换分类保留勾选。实际释放空间以执行结果为准。",
            13, Muted), 8, bottom: 11));

        foreach (var level in new[] { Risk.Manual, Risk.Caution, Risk.Blocked })
        {
            var items = scan.Items.Where(i => i.Rule.Level == level).ToArray();
            var rejected = scan.Rejected.Where(r => r.Group.Level == level).ToArray();
            long bytes = items.Sum(i => i.Metadata.Allocated) + rejected.Sum(r => r.File.Metadata?.Allocated ?? 0);
            AddFilter(level, RiskLabel(level), bytes);
            var panel = Stack();
            panels.Add(level, panel);
            Body.Children.Add(panel);
            string label = level switch
            {
                Risk.Manual => "可手选　确认安装或其他任务已结束再选",
                Risk.Caution => "不建议删除　可以勾选，需单独确认风险",
                _ => "禁止清理　保护目录只列目录本身，不展开统计"
            };
            panel.Children.Add(Gap(Text(label, 14, level == Risk.Caution ? Warning : level == Risk.Manual ? Teal : Muted, true), 4, bottom: 10));
            var groups = items.Select(i => i.Rule).Concat(rejected.Select(r => r.Group)).Distinct()
                .Select(rule => (Rule: rule, Items: items.Where(i => i.Rule == rule).ToArray(),
                    Skips: rejected.Where(r => r.Group == rule).Select(r => r.File).ToArray()))
                .OrderByDescending(g => g.Items.Sum(i => i.Metadata.Allocated) + g.Skips.Sum(i => i.Metadata?.Allocated ?? 0));
            foreach (var group in groups) panel.Children.Add(Category(group.Rule, group.Items, group.Skips));
            if (items.Length + rejected.Length == 0)
                panel.Children.Add(Gap(Text("本次未发现此类项目。", 14, Muted), bottom: 16));
        }
        Filter(null);
        SelectionFooter();
    }
}
