using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ClearMind.Core;

namespace ClearMind.Tests;

internal static partial class Program
{
    private static Dictionary<string, string> Snapshot(Samples s, string name, params string[] files)
    {
        var state = files.Where(File.Exists).ToDictionary(f => Path.GetRelativePath(s.Root, f), Samples.Hash);
        var json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(Artifacts, name + ".json"), json);
        return state;
    }

    private static void Same(Dictionary<string, string> before, Dictionary<string, string> after) =>
        Check(before.Count == after.Count && before.All(p => after.TryGetValue(p.Key, out var hash) && hash == p.Value),
            "File list or SHA-256 differs");

    private static void PumpUntil(Func<bool> ready, int seconds = 20)
    {
        var frame = new DispatcherFrame();
        var limit = Environment.TickCount64 + seconds * 1000;
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { if (ready() || Environment.TickCount64 > limit) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Check(ready(), "WPF dispatcher timeout");
    }

    private static void Ready(MainWindow window)
    {
        PumpUntil(() => window.Navigation.IsEnabled);
        window.UpdateLayout();
    }

    private static Button GetButton(DependencyObject scope, string label) =>
        Find<Button>(scope).First(b => Equals(b.Content, label));

    private static void Click(ButtonBase button)
    {
        Check(button.IsEnabled);
        if (button is CheckBox box) box.IsChecked = box.IsChecked != true;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    private static void KeyPress(UIElement target, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, key)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(e);
        if (e.Handled) return;
        e.RoutedEvent = Keyboard.KeyDownEvent;
        target.RaiseEvent(e);
    }

    private static void InWindow(Samples s, Action<MainWindow> check, params string[] args)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var window = new MainWindow(new WorkspaceViewModel(new Cleaner(new LocalContext(s.Root, () => s.Protected, new FixedClock())), new Storage(s.Root)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -15000, Top = -15000,
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0
        };
        try
        {
            window.Show();
            window.Start(args);
            Ready(window);
            check(window);
        }
        finally
        {
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static void Review(MainWindow win, Action<ReviewDialog> action)
    {
        Exception? failure = null;
        bool shown = false;
        win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var dialog = win.OwnedWindows.OfType<ReviewDialog>().SingleOrDefault();
            if (dialog == null) return;
            shown = true;
            try
            {
                Check(dialog.CancelAction.IsCancel && !dialog.Approve.IsDefault);
                Check(FocusManager.GetFocusedElement(dialog) == dialog.CancelAction);
                Check(!GetButton(win.Footer, "核对并清理").IsEnabled);
                action(dialog);
            }
            catch (Exception ex) { failure = ex; }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }));
        Click(GetButton(win.Footer, "核对并清理"));
        if (failure != null) throw failure;
        Check(shown, "No review window");
        Ready(win);
    }

    private static void WorkflowChecks()
    {
        Test("01,04 | real WPF Enter, partial selection, Esc, close, back, cancel and rescan", () =>
        {
            var s = new Samples();
            string[] paths = [s.Add(@"Temp\keep.tmp"), s.Add(@"Temp\second.tmp"), s.Add(@"Temp\recent.tmp", 1),
                s.Add(@"Temp\main.cs.tmp"), s.Add(@"CrashDumps\old.dmp", 40)];
            var before = Snapshot(s, "01-04-before", paths);
            InWindow(s, w =>
            {
                KeyPress(w, Key.Enter);
                Check(w.Model.Scan == null && w.Model.Heading == "工具箱");
                Click(GetButton(w.Body, "开始扫描"));
                Ready(w);
                KeyPress(w, Key.Enter);
                Check(w.Model.Scan is { Items.Count: 3, Rejected.Count: 2 } && w.Model.Chosen.Count == 0);
                Check(!GetButton(w.Footer, "核对并清理").IsEnabled && !w.Model.Reviewing);
                var group = Find<CheckBox>(w.Body).First();
                Click(group);
                Check(w.Model.Chosen.Count == 2 && group.IsChecked == true);
                var panels = Find<Expander>(w.Body).ToArray();
                panels[0].IsExpanded = panels[1].IsExpanded = true;
                w.UpdateLayout();
                var rejected = Find<CheckBox>(panels[1]).ToArray();
                Check(rejected.Length == 2 && rejected.All(b => !b.IsEnabled && b.IsChecked == false));
                Check(Find<TextBlock>(panels[1]).Any(b => b.Text.Contains("不足 14 天")));
                Check(Find<TextBlock>(panels[1]).Any(b => b.Text.Contains("项目源码")));
                var one = Find<CheckBox>(panels[0]).First();
                Click(one);
                Check(group.IsChecked == null);
                var chosen = w.Model.Chosen.Single();
                foreach (var method in new[] { "Esc", "Close", "Cancel", "Back" })
                {
                    Review(w, d =>
                    {
                        switch (method)
                        {
                            case "Esc": KeyPress(d.CancelAction, Key.Escape); break;
                            case "Close": d.Close(); break;
                            case "Cancel": Click(d.CancelAction); break;
                            case "Back": Click(GetButton(d, "返回清单，逐项核对路径和大小")); break;
                        }
                        Check(!d.IsVisible && !d.Confirmed);
                    });
                    Check(w.Model.Chosen.Single() == chosen && !w.Model.Reviewing);
                    Same(before, Snapshot(s, "04-" + method, paths));
                }
                Click(GetButton(w.Actions, "重新扫描"));
                Ready(w);
                Check(!GetButton(w.Footer, "核对并清理").IsEnabled && w.Model.Chosen.Count == 0);
            });
            Same(before, Snapshot(s, "01-04-after", paths));
        });

        Test("06,08,09 | long unicode path, positive review, allocated bytes and private history", () =>
        {
            var s = new Samples();
            var selected = s.Add(@"Temp\项目 🗂 中文 空格 " + new string('长', 175) + ".tmp", text: new string('q', 9001));
            var keep = s.Add(@"Temp\never remove.sav.tmp", 50, text: "SENSITIVE_SAVE");
            Check(selected.Length > 260);
            var before = Snapshot(s, "09-before", selected, keep);
            InWindow(s, w =>
            {
                Click(GetButton(w.Body, "开始扫描"));
                Ready(w);
                var candidate = w.Model.Scan!.Items.Single();
                var group = Find<CheckBox>(w.Body).First();
                Click(group);
                Find<Expander>(w.Body).First().IsExpanded = true;
                w.UpdateLayout();
                Check(Find<TextBlock>(w.Body).Any(b => b.Text == selected));
                Review(w, d =>
                {
                    Click(d.Approve);
                    Check(!d.Approve.IsEnabled && d.Confirmed);
                });
                var report = w.Model.Report!;
                Check(report.Summary is { Succeeded: 1, Selected: 1, Failed: 0, Pending: 0, Skipped: 0 });
                Check(report.Summary.Deleted == candidate.Metadata.Allocated && report.SelectedBytes == candidate.Metadata.Allocated);
                Check(MainWindow.ReportText(report).Contains("实际占用") && MainWindow.Delta(null) == "无法测量");
                Check(GetButton(w.Actions, "复制报告").IsEnabled && w.Model.Scan == null && !File.Exists(selected));
                Console.WriteLine($"Length {candidate.Metadata.Length}, allocated {candidate.Metadata.Allocated}, path length {selected.Length}");
            });
            before.Remove(Path.GetRelativePath(s.Root, selected));
            Same(before, Snapshot(s, "09-after", selected, keep));
            var history = Path.Combine(s.Root, "ClearMind", "history.json");
            var records = new Storage(s.Root);
            Check(records.List().Single().Succeeded == 1);
            using (var doc = JsonDocument.Parse(File.ReadAllText(history)))
            {
                var row = doc.RootElement[0];
                Check(row.EnumerateObject().Select(x => x.Name).ToHashSet().SetEquals(
                    ["Time", "Rules", "Selected", "Succeeded", "Skipped", "Failed", "Pending", "Deleted", "FreeChange"]));
                Check(row.GetProperty("Rules").GetString() == Catalog.Version && row.GetProperty("Time").TryGetDateTimeOffset(out _));
                Check(row.EnumerateObject().Where(x => x.Name is not ("Rules" or "Time"))
                    .All(p => p.Value.ValueKind is JsonValueKind.Number or JsonValueKind.Null));
            }
            records.Save(new(false, []));
            var options = Path.Combine(s.Root, "ClearMind", "settings.json");
            var unchanged = Snapshot(s, "08-before", keep, options);
            records.ClearHistory();
            Check(File.ReadAllText(history) == "[]");
            InWindow(s, w => Check(w.Model.Records.List().Count == 0 && !w.Model.Records.Load().KeepHistory), "--page", "history");
            Same(unchanged, Snapshot(s, "08-after", keep, options));
        });
    }
}
