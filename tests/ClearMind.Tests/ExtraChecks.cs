using ClearMind.Core;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ClearMind.Tests;

internal static partial class Program
{
    private static void ExtraChecks(string[] args)
    {
        Test("actual --scan startup and WPF dispatcher", () =>
        {
            var s = new Samples();
            var old = s.Add(@"Temp\old.tmp");
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-18));
            var previous = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var window = new MainWindow(s.Root);
                window.Start(["--scan"]);
                var frame = new DispatcherFrame();
                var timeout = Environment.TickCount64 + 8000;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                timer.Tick += (_, _) =>
                {
                    if (window.Navigation.IsEnabled || Environment.TickCount64 > timeout) frame.Continue = false;
                };
                timer.Start();
                Dispatcher.PushFrame(frame);
                timer.Stop();
                Capture(window,"launch");
                Check(window.Title.Contains("只读") && window.Heading.Text == "磁盘清理");
                Check(window.Navigation.IsEnabled && window.Subtitle.Text.Contains("发现 1 个候选"));
                Check(!Find<Button>(window.Footer).Any() && Find<CheckBox>(window.Body).All(box => !box.IsEnabled));
                Check(File.Exists(old) && !Directory.Exists(Path.Combine(s.Root,"ClearMind")));
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        });

        if (args.Contains("--require-symlinks"))
        {
            Test("real file and directory symlinks", () =>
            {
                var s = new Samples();
                var target = s.Add(@"other\original.tmp", 45);
                var hash = Samples.Hash(target);
                Directory.CreateDirectory(s.Temp);
                var alias = Path.Combine(s.Temp, "link.tmp");
                File.CreateSymbolicLink(alias, target);
                Directory.CreateSymbolicLink(s.Dumps, Path.GetDirectoryName(target)!);
                var result = s.Engine.Scan();
                Check(result.Items.Count == 0 && result.Issues.Count > 0);
                Check(!s.Engine.Inspect(alias).Verdict.Eligible && Analyzer.Walk(s.Temp, default).Count == 0);
                Directory.CreateSymbolicLink(Path.Combine(s.Temp, "nested"), Path.GetDirectoryName(target)!);
                var full = new Cleaner(new LocalContext(s.Root, () => [], new FixedClock())).ScanTemp();
                Check(full.Items.Count == 0 && full.Rejected.Count == 2 && Samples.Hash(target) == hash);
                Check(Samples.Hash(target) == hash);
            });
        }

        Test("simulated access denied when revalidating", () =>
        {
            var s = new Samples();
            var file = s.Add(@"Temp\protected.tmp");
            var deny = false;
            var cleaner = new FixtureSession(s.Root, () => deny ? throw new UnauthorizedAccessException() : [], new FixedClock());
            var scan = cleaner.Scan();
            var batch = cleaner.Freeze(scan, scan.Items);
            deny = true;
            var report = cleaner.ConfirmAndRun(batch, default);
            Check(report.Summary.Skipped == 1 && report.Summary.Deleted == 0 && File.Exists(file));
            Check(report.Issues.Single().Contains("权限"));
        });

        Test("hidden, read-only, offline and remote paths", () =>
        {
            var s = new Samples();
            var p = s.Add(@"Temp\hidden.tmp");
            var q = s.Add(@"Temp\readOnly.tmp");
            File.SetAttributes(p, FileAttributes.Hidden);
            File.SetAttributes(q, FileAttributes.ReadOnly);
            Check(s.Engine.Scan().Items.Count == 0);
            File.SetAttributes(q, FileAttributes.Normal);
            var entry = s.Engine.Scan().Items.Single();
            Check(!Catalog.Explain(s.Root, q, entry.Metadata with { Attributes = FileAttributes.Offline },
                FixedClock.Now.UtcDateTime, []).Eligible);
            Check(!LocalFiles.IsLocal(@"\\server\share\file.tmp") && !LocalFiles.IsLocal(@"C:\bad.tmp:ads"));
            Check(!LocalFiles.IsLocal(@"\\?\GLOBALROOT") && !LocalFiles.IsLocal(@"C:\bad.\file.tmp"));
        });

        Test("pre-cancelled scan invalidates old batch", () =>
        {
            var s = new Samples();
            var p = s.Add(@"Temp\old.tmp");
            var scan = s.Engine.Scan();
            var batch = s.Engine.Freeze(scan, scan.Items);
            try { s.Engine.Scan(new CancellationToken(true)); throw new Exception("ignored cancellation"); }
            catch (OperationCanceledException) { }
            Rejected(() => s.Engine.ConfirmAndRun(batch, default));
            Check(File.Exists(p));
        });
    }
}
