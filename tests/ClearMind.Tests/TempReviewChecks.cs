using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ClearMind.Core;

namespace ClearMind.Tests;

internal static partial class Program
{
    private static void TempReviewChecks()
    {
        Test("Temp | recursive groups, unknown data, hard exclusions and mode isolation", () =>
        {
            var s = new Samples();
            var old = s.Add(@"Temp\old.tmp", 7);
            var trace = s.Add(@"Temp\logs\a.etl", 3);
            var wheel = s.Add(@"Temp\pip-unpack-test\library.whl", 1);
            var recent = s.Add(@"Temp\a.tmp", 7, 1);
            var pkg = s.Add(@"Temp\staging\install.vsix");
            var bin = s.Add(@"Temp\transfer\payload.bin");
            var data = s.Add(@"Temp\unknown");
            s.Add(@"Temp-elsewhere\out.bin");
            s.Add(@"CrashDumps\out.dmp", 31);
            var hidden = s.Add(@"Temp\invisible.log");
            File.SetAttributes(hidden, FileAttributes.Hidden);
            var link = s.Add(@"Temp\shared.tmp");
            Check(CreateHardLinkW(Path.Combine(s.Root, "outside"), link, IntPtr.Zero));
            var keep = s.Add(@"Temp\files\held.log");
            s.Protected = [keep];
            var save = s.Add(@"Temp\Saves\slot.dat");
            string[] blocked = [hidden, link, keep, s.Add(@"Temp\future.tmp", -1), s.Add(@"Temp\sub\code.cs.tmp"),
                s.Add(@"Temp\sub\base.vhdx.tmp"), s.Add(@"Temp\sub\app.sys"),
                s.Add(@"Temp\sub\script.mjs"), s.Add(@"Temp\level.sav.tmp.tmp"), s.Add(@"Temp\volume.vhdx")];
            var runtime = s.Add(@"Temp\.net\app\lib.dll");
            var scanner = new Cleaner(new LocalContext(s.Root, () => s.Protected, new FixedClock()));
            Check(scanner.Scan().Items.Single().Path.EndsWith("out.dmp"));
            var result = scanner.ScanTemp();
            Check(result.IsTemp && result.Items.Count == 7);
            Check(result.Items.Where(e => e.Rule.Level == Risk.Manual).Select(e => e.Path).ToHashSet()
                .SetEquals([old, trace, wheel]));
            Check(result.Items.Where(e => e.Rule.Level == Risk.Caution).Select(e => e.Path).ToHashSet()
                .SetEquals([recent, pkg, bin, data]));
            Check(blocked.All(p => result.Rejected.Any(r => r.File.Path == p && r.Group.Level == Risk.Blocked)));
            Check(result.Rejected.Any(r => r.File.IsDirectory && r.File.Path == Path.GetDirectoryName(save)) && File.Exists(save));
            Check(result.Rejected.Any(r => r.File.IsDirectory && r.File.Path.EndsWith(".net")) && File.Exists(runtime));
            Check(result.Items.All(e => scanner.Inspect(e.Path).TempRule == e.Rule));
            Check(!TempPolicy.Contains(s.Root, Path.Combine(s.Root, @"Temp-elsewhere\out.bin")));
            Check(!TempPolicy.Contains(s.Root, Path.Combine(s.Temp, @"..\outside.tmp")));
            Check(!TempPolicy.Contains(s.Root, s.Temp));
            Check(result.Items.All(e => e.Verdict.Eligible) && !result.Rejected.Any(e => e.File.Verdict.Eligible));
            Check(result.Items.Sum(e => e.Metadata.Allocated) + result.Rejected.Sum(r => r.File.Metadata?.Allocated ?? 0) == result.MeasuredBytes);
            try { scanner.ScanTemp(new CancellationToken(true)); Check(false); }
            catch (OperationCanceledException) { }
            Rejected(() => new Executor(scanner).Freeze(result, result.Items));
        });
        Test("Temp | extra approval is tied to the exact selection, only the chosen file can go", () =>
        {
            var s = new Samples();
            var pick = s.Add(@"Temp\pkg\lib.vsix");
            var leave = s.Add(@"Temp\pkg\another.vsix");
            var old = s.Add(@"Temp\logs\other.log");
            var scanner = new Cleaner(new LocalContext(s.Root, () => s.Protected, new FixedClock()));
            var executor = new Executor(scanner);
            var scan = scanner.ScanTemp();
            var item = scan.Items.Single(e => e.Path == pick);
            Rejected(() => executor.Freeze(scan, [item with { Rule = Catalog.Temp }]));
            var first = executor.Freeze(scan, scan.Items);
            Rejected(() => executor.Authorize(first));
            executor.AcknowledgeRisk(first);
            executor.Discard(first);
            var actual = executor.Freeze(scan, [item]);
            Rejected(() => executor.AcknowledgeRisk(first));
            Rejected(() => executor.Authorize(actual));
            executor.AcknowledgeRisk(actual);
            Rejected(() => executor.Execute(actual, default));
            executor.Authorize(actual);
            Check(executor.Execute(actual, default).Summary.Succeeded == 1);
            Check(!File.Exists(pick) && File.Exists(leave) && File.Exists(old));
            Rejected(() => executor.Authorize(actual));
        });
        Test("Temp | changed, newly protected, locked, linked and moved parents are retained", () =>
        {
            var s = new Samples();
            var protect = s.Add(@"Temp\sub\safe.tmp");
            var locked = s.Add(@"Temp\sub\locked.tmp");
            var edit = s.Add(@"Temp\sub\changed.log");
            var shared = s.Add(@"Temp\sub\linked.log");
            var moved = s.Add(@"Temp\old\move.log");
            var scanner = new Cleaner(new LocalContext(s.Root, () => s.Protected, new FixedClock()));
            var executor = new Executor(scanner);
            var scan = scanner.ScanTemp();
            var batch = executor.Freeze(scan, scan.Items);
            executor.Authorize(batch);
            s.Protected = [protect];
            using var stream = File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None);
            File.AppendAllText(edit, "changed");
            Check(CreateHardLinkW(Path.Combine(s.Root, "alias"), shared, IntPtr.Zero));
            var source = Path.GetFullPath(Path.GetDirectoryName(moved)!);
            var target = Path.GetFullPath(Path.Combine(s.Temp, "saved"));
            Check(s.Temp.StartsWith(Artifacts + "\\", StringComparison.OrdinalIgnoreCase) &&
                  Path.GetDirectoryName(source) == s.Temp && Path.GetDirectoryName(target) == s.Temp);
            Directory.Move(source, target);
            s.Add(@"Temp\old\move.log");
            var report = executor.Execute(batch, default);
            Check(report.Summary is { Succeeded: 0, Skipped: 5 } && scan.Items.All(i => File.Exists(i.Path)));
        });
        Test("Temp | WPF filters, mixed review, risk cancellation and one-shot approval", () =>
        {
            var s = new Samples();
            var regular = s.Add(@"Temp\archive\log.log", 5, text: new string('a', 10240));
            var package = s.Add(@"Temp\stage\addon.vsix", 2, text: new string('a', 130000));
            var other = s.Add(@"Temp\transfer\part.bin", 1, text: new string('a', 32000));
            var keep = s.Add(@"Temp\image.vhdx", 3, text: new string('a', 16384));
            var screenshot = new MainWindow(s.Root);
            screenshot.Model.Scan = new Cleaner(new LocalContext(s.Root, () => [], new FixedClock())).ScanTemp();
            screenshot.Start(["--page", "clean"]);
            Capture(screenshot, "demo-temp");
            screenshot.Close();
            InWindow(s, w =>
            {
                Click(GetButton(w.Body, "Temp 分类扫描"));
                Ready(w);
                var model = w.Model;
                Check(model.Scan is { IsTemp: true, Items.Count: 3, Rejected.Count: 1 });
                Check(!model.CanReview && model.Chosen.Count == 0 && Find<Button>(w.FilterBar).Count() == 4);
                var filters = Find<Button>(w.FilterBar).ToArray();
                void SelectView(int i) { Click(filters[i]); w.UpdateLayout(); }
                void Pick(string name) => Click(Find<CheckBox>(w.Body).Single(b =>
                    System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(name, StringComparison.Ordinal)));
                SelectView(1);
                Pick("旧日志");
                SelectView(2);
                Pick("扩展安装包");
                SelectView(3);
                Check(Find<CheckBox>(w.Body).Where(c => c.IsVisible).All(c => !c.IsEnabled));
                Check(model.Chosen.Count == 2);
                SelectView(0);
                Check(Find<TextBlock>(w.Footer).Any(t => t.Text.Contains("1 个不建议")));
                Check(Find<Button>(w.FilterBar).Count() == 4);
                void ReviewMixed(bool acknowledge, bool approve)
                {
                    Exception? error = null;
                    bool risk = false, final = false;
                    w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                    {
                        var warning = w.OwnedWindows.OfType<RiskDialog>().SingleOrDefault();
                        try
                        {
                            Check(warning != null);
                            risk = true;
                            Check(!warning!.ContinueAction.IsEnabled && warning.Consent.IsChecked == false);
                            Check(FocusManager.GetFocusedElement(warning) == warning.CancelAction);
                            Check(!Find<TextBlock>(warning).Any(t => t.Text.Contains("旧日志")));
                            Check(File.Exists(package) && File.Exists(regular));
                            if (!acknowledge) { KeyPress(warning.CancelAction, Key.Escape); return; }
                            Click(warning.Consent);
                            Check(warning.ContinueAction.IsEnabled);
                            w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                            {
                                var dialog = w.OwnedWindows.OfType<ReviewDialog>().SingleOrDefault();
                                try
                                {
                                    Check(dialog != null && File.Exists(package) && File.Exists(regular));
                                    final = true;
                                    Check(dialog!.Approve.Content.ToString() == "永久删除 2 项");
                                    Click(approve ? dialog.Approve : dialog.CancelAction);
                                }
                                catch (Exception e) { error = e; }
                                finally { if (dialog?.IsVisible == true) dialog.Close(); }
                            }));
                            Click(warning.ContinueAction);
                        }
                        catch (Exception e) { error = e; }
                        finally { if (warning?.IsVisible == true) warning.Close(); }
                    }));
                    Click(GetButton(w.Footer, "核对并清理"));
                    Ready(w);
                    if (error != null) throw error;
                    Check(risk && final == acknowledge);
                }
                ReviewMixed(false, false);
                Check(File.Exists(package) && File.Exists(regular) && model.Chosen.Count == 2);
                ReviewMixed(true, false);
                Check(File.Exists(package) && File.Exists(regular) && model.Chosen.Count == 2);
                ReviewMixed(true, true);
                Check(model.Report?.Summary.Succeeded == 2 && !File.Exists(package) && !File.Exists(regular));
                Check(File.Exists(other) && File.Exists(keep) && model.Chosen.Count == 0);
                Click(GetButton(w.Actions, "重新扫描"));
                Ready(w);
                Check(model.Scan is { IsTemp: true, Items.Count: 1 } && !model.CanReview);
            });
        });

        Test("Temp | read-only mode stays read-only after switch", () =>
        {
            var s = new Samples();
            var path = s.Add(@"Temp\package.zip");
            InWindow(s, w =>
            {
                Click(GetButton(w.Actions, "Temp 分类扫描"));
                Ready(w);
                Check(w.Model.PreviewOnly && w.Model.Scan is { IsTemp: true, Items.Count: 1 });
                Check(!Find<Button>(w.Footer).Any() && Find<CheckBox>(w.Body).All(c => !c.IsEnabled) && File.Exists(path));
            }, "--scan");
        });
    }
}
