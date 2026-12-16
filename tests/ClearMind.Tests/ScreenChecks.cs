using ClearMind.Core;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
            Assign(window, "scan", scan);
            var tabs = window.Navigation.Children.OfType<RadioButton>().ToArray();
            tabs[1].IsChecked = true;
            Capture(window, "list");
            var confirm = Find<Button>(window.Footer).Single(x => Equals(x.Content, "核对并清理"));
            var group = Find<CheckBox>(window.Body).First();
            Check(group.IsChecked == false && !confirm.IsEnabled && !confirm.IsDefault);
            group.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, group));
            Check(confirm.IsEnabled && group.IsChecked == true);
            var panel = Find<Expander>(window.Body).First();
            Capture(window, "selected");
            panel.IsExpanded = true;
            Capture(window, "expanded");
            var item = Find<CheckBox>(panel).First();
            item.IsChecked = false;
            item.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, item));
            var selected = (HashSet<Entry>)Field(window, "chosen").GetValue(window)!;
            Check(group.IsChecked == null && selected.Count == 1);
            var batch = s.Engine.Freeze(scan, selected);
            var dialog = new ReviewDialog(batch, scan.Items.Count - 1);
            Check(dialog.CancelAction.IsCancel && !dialog.Approve.IsDefault && FocusManager.GetFocusedElement(dialog) == dialog.CancelAction);
            dialog.Close();
            Check(File.Exists(one) && File.Exists(two) && selected.Count == 1);
            typeof(MainWindow).GetMethod("ResetScan", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null);
            Check(selected.Count == 0);
            var iso = s.Add(@"Temp\setup.iso");
            Assign(window, "analysis", Analyzer.Walk(s.Root, default));
            tabs[2].IsChecked = true; Capture(window, "analysis");
            Assign(window, "inspection", s.Engine.Inspect(iso));
            tabs[3].IsChecked = true; Capture(window, "inspect");
            tabs[4].IsChecked = true; Capture(window, "history");
            tabs[5].IsChecked = true; Capture(window, "settings");
        });
        ExecutionChecks();
    }

    static partial void ExecutionChecks();
    private static FieldInfo Field(object target, string name) =>
        target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static void Assign(object target, string name, object value) => Field(target, name).SetValue(target, value);
    private static IEnumerable<T> Find<T>(DependencyObject obj) where T : DependencyObject
    {
        if (obj is T item) yield return item;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(obj); i++)
            foreach (var child in Find<T>(VisualTreeHelper.GetChild(obj, i))) yield return child;
    }
}
