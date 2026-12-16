using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClearMind.Core;
using static ClearMind.Ui;

namespace ClearMind;

// A separate, cancel-by-default step. This window cannot authorize deletion.
internal sealed class RiskDialog : Window
{
    internal readonly Button CancelAction, ContinueAction;
    internal readonly CheckBox Consent;
    internal bool Acknowledged { get; private set; }

    internal RiskDialog(Batch batch)
    {
        var warnings = batch.Items.Where(e => e.Rule.Level == Risk.Caution).ToArray();
        if (warnings.Length == 0) throw new InvalidOperationException();
        Title = "单独确认风险";
        Style = (Style)Application.Current.FindResource(typeof(Window));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(570, SystemParameters.WorkArea.Width);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        var list = Stack();
        foreach (var group in warnings.GroupBy(e => e.Rule))
        {
            list.Children.Add(Text($"{group.Key.Title}　{group.Count():N0} 个 · {Size(group.Sum(e => e.Metadata.Allocated))}",
                15, MainWindow.Warning, true, 14));
            list.Children.Add(Text(group.Key.Impact, 14, Muted, top: 4));
        }
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 360, 96, 300) };
        CancelAction = ActionButton("返回清单", () => DialogResult = false, "Neutral");
        CancelAction.IsCancel = true;
        Consent = new CheckBox
        {
            Content = Text("我已核对这些项目，了解可能中断任务或丢失数据，仍要继续。", 14, bold: true),
            IsChecked = false, VerticalContentAlignment = VerticalAlignment.Center
        };
        ContinueAction = ActionButton("继续核对", () =>
        {
            if (!IsVisible || Consent.IsChecked != true || Acknowledged) return;
            Acknowledged = true;
            DialogResult = true;
        }, "Primary", 10);
        ContinueAction.IsEnabled = false;
        Consent.Checked += (_, _) => ContinueAction.IsEnabled = true;
        Consent.Unchecked += (_, _) => ContinueAction.IsEnabled = false;
        var actions = Gap(Row(CancelAction, ContinueAction), 18);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        Content = Gap(Stack(Text($"不建议删除的 {warnings.Length:N0} 项", 21, MainWindow.Warning, true),
            Text($"占用 {Size(warnings.Sum(e => e.Metadata.Allocated))}。本步不删除文件，下一步还要确认完整清单。", 14, Muted, top: 8),
            scroll, Gap(Consent, 20), actions), 22, 26, 26, 22);
        FocusManager.SetFocusedElement(this, CancelAction);
        ContentRendered += (_, _) => CancelAction.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            DialogResult = false;
        };
    }
}
