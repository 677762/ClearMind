using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClearMind.Core;
using static ClearMind.Ui;

namespace ClearMind;

internal sealed class ReviewDialog : Window
{
    internal readonly Button CancelAction;
    internal readonly Button Approve;
    internal bool Confirmed { get; private set; }

    internal ReviewDialog(Batch batch, bool demo)
    {
        Title = "核对清理清单";
        Style = (Style)Application.Current.FindResource(typeof(Window));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(570, SystemParameters.WorkArea.Width);
        MaxHeight = Math.Max(340, SystemParameters.WorkArea.Height - 40);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        int count = batch.Items.Count;
        var list = Stack(Text($"确认永久删除 {count:N0} 个文件？", 21, bold: true));
        var details = Stack();
        foreach (var group in batch.Items.GroupBy(e => e.Rule))
        {
            bool caution = group.Key.Level == Risk.Caution;
            string prefix = caution ? "不建议 · " : "";
            details.Children.Add(Text($"{prefix}{group.Key.Title}　{group.Count():N0} 个，{Size(group.Sum(i => i.Metadata.Allocated))}",
                14, caution ? MainWindow.Warning : Ink, true, 10));
        }
        if (batch.Source.IsTemp)
        {
            var rows = new ListBox
            {
                MaxHeight = 155, ItemsSource = batch.Items.Select(e => e.Path).ToArray(),
                FontSize = 13, Margin = new Thickness(0, 6, 0, 0)
            };
            details.Children.Add(new Expander { Header = "查看已选文件的完整路径", Content = rows, Margin = new Thickness(0, 12, 0, 0) });
        }
        list.Children.Add(new ScrollViewer { Content = details, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 410, 80, 310) });
        int retained = batch.Source.Items.Count - count;
        list.Children.Add(Text($"保留 {retained:N0} 个未选候选和 {batch.Source.Skipped:N0} 个不可勾选的项目。", 14, Muted, top: 10));
        list.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8), Background = Paint("#FFF0E7"),
            Padding = new Thickness(14), Margin = new Thickness(0, 18, 0, 6),
            Child = Text(demo ? "演示模式不会删除任何文件。" : "不经过回收站，净空无法恢复这些文件。", 14, "#A43F20", true)
        });
        var back = Gap(ActionButton("返回清单，逐项核对路径和大小", () => DialogResult = false, "Link"), 8);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        list.Children.Add(back);
        CancelAction = ActionButton("取消", () => DialogResult = false, "Neutral");
        CancelAction.MinWidth = 100;
        CancelAction.IsCancel = true;
        Approve = ActionButton($"永久删除 {count:N0} 项", Accept, "Danger", 12);
        Approve.IsEnabled = !demo;
        var row = Gap(Row(CancelAction, Approve), 22);
        row.HorizontalAlignment = HorizontalAlignment.Right;
        list.Children.Add(row);
        Content = Gap(list, 24, 28, 28, 26);
        FocusManager.SetFocusedElement(this, CancelAction);
        ContentRendered += (_, _) => CancelAction.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            DialogResult = false;
        };
    }

    private void Accept()
    {
        if (Confirmed || !Approve.IsEnabled || !IsVisible) return;
        Approve.IsEnabled = false;
        Confirmed = true;
        DialogResult = true;
    }
}
