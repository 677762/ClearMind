using ClearMind.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ClearMind.Tests;

internal static partial class Program
{
    static partial void MoreTests()
    {
        Test("selection, review and reset", () =>
        {
            var s = new Samples();
            var one = s.Add(@"Temp\one.tmp");
            var two = s.Add(@"Temp\two.tmp");
            s.Add(@"CrashDumps\three.dmp", 32);
            var window = new MainWindow(s.Root);
            window.Start([]);
            var scan = s.Engine.Scan();
            window.Model.Scan = scan;
            var tabs = window.Navigation.Children.OfType<RadioButton>().ToArray();
            tabs[1].IsChecked = true;
            Capture(window, "list");
            var confirm = Find<Button>(window.Footer).Single(x => Equals(x.Content, "核对并清理"));
            var group = Find<CheckBox>(window.Body).First();
            Check(group.IsChecked == false && !confirm.IsEnabled && !confirm.IsDefault);
            Click(group);
            Check(confirm.IsEnabled && group.IsChecked == true);
            var panel = Find<Expander>(window.Body).First();
            Capture(window, "selected");
            panel.IsExpanded = true;
            Capture(window, "expanded");
            var item = Find<CheckBox>(panel).First();
            Click(item);
            var selected = window.Model.Chosen;
            Check(group.IsChecked == null && selected.Count == 1);
            var batch = s.Engine.Freeze(scan, selected);
            var dialog = new ReviewDialog(batch, false);
            Check(dialog.CancelAction.IsCancel && !dialog.Approve.IsDefault && FocusManager.GetFocusedElement(dialog) == dialog.CancelAction);
            dialog.Close();
            Check(File.Exists(one) && File.Exists(two) && selected.Count == 1);
            window.Model.ResetScan();
            Check(selected.Count == 0);
            var iso = s.Add(@"Temp\setup.iso");
            window.Model.Analysis = Analyzer.Walk(s.Root, default);
            tabs[2].IsChecked = true; Capture(window, "analysis");
            window.Model.Inspection = s.Engine.Inspect(iso);
            tabs[3].IsChecked = true; Capture(window, "inspect");
            tabs[4].IsChecked = true; Capture(window, "history");
            tabs[5].IsChecked = true; Capture(window, "settings");
        });
        Test("redacted documentation renders using synthetic demo records", () =>
        {
            var s = new Samples();
            var demo = new DemoSource();
            var window = new MainWindow(s.Root) { Height = 700, Width = 1080 };
            window.Start([]);
            window.Model.Scan = demo.Scan(default, null);
            window.Model.Analysis = demo.Analyze("", default, null);
            window.Model.Inspection = demo.Inspect(@"D:\Downloads\Win11_x64.iso");
            var tabs = window.Navigation.Children.OfType<RadioButton>().ToArray();
            tabs[1].IsChecked = true;
            Capture(window, "demo-empty");
            Click(Find<CheckBox>(window.Body).First());
            Capture(window, "demo-selection");
            tabs[2].IsChecked = true;
            Capture(window, "demo-folders");
            Click(GetButton(window.Body, "大文件 Top 20"));
            Capture(window, "demo-files");
            tabs[3].IsChecked = true;
            Capture(window, "demo-inspect");
            window.Close();
        });
        ExecutionChecks();
    }

    static partial void ExecutionChecks();
    private static IEnumerable<T> Find<T>(DependencyObject obj) where T : DependencyObject
    {
        if (obj is T item) yield return item;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(obj); i++)
            foreach (var child in Find<T>(VisualTreeHelper.GetChild(obj, i))) yield return child;
    }
}
