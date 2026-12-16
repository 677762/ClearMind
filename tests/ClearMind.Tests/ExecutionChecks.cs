using System.Diagnostics;
using ClearMind.Core;

namespace ClearMind.Tests;

internal static partial class Program
{
    private sealed class Callback(Action<ProgressInfo> callback) : IProgress<ProgressInfo>
    {
        public void Report(ProgressInfo value) => callback(value);
    }

    private static void Rejected(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Stale, forged or repeated operation accepted");
    }

    private static void Junction(string link, string target)
    {
        var process = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(link)! };
        Check(Path.GetDirectoryName(link) == Path.GetDirectoryName(target));
        // Names are fixed by the test. A junction does not require Developer Mode.
        Check(Path.GetFileName(link) == "Temp" && Path.GetFileName(target) == "other");
        process.Arguments = "/d /c mklink /J Temp other";
        using var p = Process.Start(process)!;
        p.WaitForExit();
        Check(p.ExitCode == 0, "Test junction could not be created");
    }

    static partial void ExecutionChecks()
    {
        Test("directory junction, including replacement after scan", () =>
        {
            var s = new Samples();
            var original = s.Add(@"Temp\old.tmp");
            var hash = Samples.Hash(original);
            var scan = s.Engine.Scan();
            var batch = s.Engine.Freeze(scan, scan.Items);
            var deep = new Cleaner(new LocalContext(s.Root, () => [], new FixedClock()));
            var full = deep.ScanTemp();
            var executor = new Executor(deep);
            var manual = executor.Freeze(full, full.Items);
            executor.Authorize(manual);
            var target = Path.Combine(s.Root, "other");
            Directory.Move(s.Temp, target);
            Junction(s.Temp, target);
            var report = s.Engine.ConfirmAndRun(batch, default);
            Check(report.Summary.Skipped == 1 && s.Engine.Scan().Items.Count == 0);
            Check(executor.Execute(manual, default).Summary.Skipped == 1 && deep.ScanTemp().Items.Count == 0);
            Check(!s.Engine.Inspect(original).Verdict.Eligible);
            Check(Analyzer.Walk(s.Temp, default).Count == 0);
            Check(Samples.Hash(Path.Combine(target, "old.tmp")) == hash);
        });

        Test("outside, unselected, added and re-submitted files", () =>
        {
            var s = new Samples();
            var selected = s.Add(@"Temp\selected.tmp");
            var keep = s.Add(@"Temp\unselected.tmp");
            var outside = s.Add(@"elsewhere\selected.tmp");
            var scan = s.Engine.Scan();
            var selection = scan.Items.Where(x => x.Path == selected).ToList();
            var batch = s.Engine.Freeze(scan, selection);
            selection.Add(scan.Items.Single(i => i.Path == keep));
            var added = s.Add(@"Temp\added.tmp");
            var before = new[] { keep, added, outside }.ToDictionary(x => x, Samples.Hash);
            var result = s.Engine.ConfirmAndRun(batch, default);
            Check(result.Summary is { Selected: 1, Succeeded: 1, Skipped: 0, Failed: 0, Pending: 0 } && result.Summary.Deleted == batch.Items.Single().Metadata.Allocated && !File.Exists(selected),
                string.Join("\n", result.Issues));
            Check(before.All(x => Samples.Hash(x.Key) == x.Value));
            Rejected(() => s.Engine.ConfirmAndRun(batch, default));
            Rejected(() => s.Engine.Freeze(scan, selection));
            var win = new MainWindow(s.Root);
            win.Start([]);
            win.Model.Report = result;
            win.Navigation.Children.OfType<System.Windows.Controls.RadioButton>().ElementAt(1).IsChecked = true;
            Capture(win, "report");
        });

        Test("changed, replaced and busy items", () =>
        {
            var s = new Samples();
            var replace = s.Add(@"Temp\replaced.tmp");
            var change = s.Add(@"Temp\updated.tmp");
            var locked = s.Add(@"Temp\locked.tmp");
            var size = s.Add(@"Temp\size.tmp");
            var scan = s.Engine.Scan();
            var batch = s.Engine.Freeze(scan, scan.Items);
            File.Move(replace, Path.Combine(s.Root, "old"));
            s.Add(@"Temp\replaced.tmp", text: "another");
            s.Add(@"Temp\updated.tmp", text: "changed");
            File.AppendAllText(size, "!");
            var late = s.Add(@"Temp\late.tmp");
            string[] paths = [replace, change, locked, size, late];
            var before = Snapshot(s, "05-before", paths);
            using (File.Open(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var report = s.Engine.ConfirmAndRun(batch, default);
                Check(report.Summary is { Selected: 4, Skipped: 4, Succeeded: 0 } && report.Issues.Count == 4, string.Join(", ", report.Issues));
            }
            Same(before, Snapshot(s, "05-after", paths));
        });

        Test("05 | 64 same-size rewrites restoring last-write timestamps must all survive", () =>
        {
            var s = new Samples();
            var paths = Enumerable.Range(0, 64).Select(n => s.Add($@"Temp\rapid-{n:00}.tmp", text: "previous")).ToArray();
            var scan = s.Engine.Scan();
            Check(scan.Items.Count == paths.Length, $"Expected {paths.Length} stable items, got {scan.Items.Count}. " +
                string.Join(", ", scan.Rejected.Select(i => i.File.Verdict.Reason).Distinct()));
            var batch = s.Engine.Freeze(scan, scan.Items);
            foreach (var item in batch.Items)
            {
                File.WriteAllText(item.Path, "modified");
                File.SetLastWriteTimeUtc(item.Path, item.Metadata.LastWrite);
            }
            var before = Snapshot(s, "05-fast-before", paths);
            int journals = scan.Items.Count(i => i.Metadata.UpdateSequence != null);
            var result = s.Engine.ConfirmAndRun(batch, default);
            Console.WriteLine($"Same-length rewrites: {journals} with USN, {paths.Length-journals} stable snapshots, {result.Summary.Skipped} skipped.");
            Check(result.Summary is { Succeeded: 0, Skipped: 64, Failed: 0, Pending: 0 });
            Same(before, Snapshot(s, "05-fast-after", paths));
        });

        Test("new hard link, protection, attributes or missing file", () =>
        {
            var s = new Samples();
            var linked = s.Add(@"Temp\link.tmp");
            var keep = s.Add(@"Temp\protect.tmp");
            var missing = s.Add(@"Temp\missing.tmp");
            var readOnly = s.Add(@"Temp\read-only.tmp");
            var scan = s.Engine.Scan();
            var batch = s.Engine.Freeze(scan, scan.Items);
            Check(CreateHardLinkW(Path.Combine(s.Root, "other"), linked, IntPtr.Zero));
            s.Protected = [keep];
            File.Move(missing, Path.Combine(s.Root, "moved"));
            File.SetAttributes(readOnly, FileAttributes.ReadOnly);
            var report = s.Engine.ConfirmAndRun(batch, default);
            Check(report.Summary is { Selected: 4, Skipped: 4, Succeeded: 0 });
            Check(new[] { linked, keep, readOnly }.All(File.Exists));
            File.SetAttributes(readOnly, FileAttributes.Normal);
        });

        Test("cancel, forgery and stale scan", () =>
        {
            var s = new Samples();
            var path = s.Add(@"Temp\one.tmp");
            var scan = s.Engine.Scan();
            var batch = s.Engine.Freeze(scan, scan.Items);
            s.Engine.Discard(batch);
            Rejected(() => s.Engine.ConfirmAndRun(batch, default));
            Rejected(() => s.Engine.Freeze(scan, []));
            Rejected(() => s.Engine.Freeze(scan, [scan.Items[0] with { Path = Path.Combine(s.Root, "other.tmp") }]));
            Rejected(() => s.Engine.ConfirmAndRun(new Batch(scan, scan.Items), default));
            var old = s.Engine.Freeze(scan, scan.Items);
            s.Engine.Scan();
            Rejected(() => s.Engine.ConfirmAndRun(old, default));
            Check(File.Exists(path));
        });

        Test("03,06 | frozen but unconfirmed, cross-session and concurrent authorization are rejected", () =>
        {
            var s = new Samples();
            string[] paths = [s.Add(@"Temp\one.tmp"), s.Add(@"Temp\sub\one.tmp"), s.Add(@"other\one.tmp"),
                s.Add(@"Temp\Saves\one.tmp"), s.Add(@"Temp\one.sav.tmp")];
            s.Protected = [Path.Combine(s.Temp, "Saves")];
            var before = Snapshot(s, "03-before", paths);
            var scan = s.Engine.Scan();
            Check(scan.Items.Count == 1 && scan.Items[0].Path == paths[0]);
            var batch = s.Engine.Freeze(scan, scan.Items);
            var execution = s.Engine.Execution;
            Rejected(() => execution.Execute(batch, default));
            var other = new Samples().Engine.Execution;
            Rejected(() => other.Authorize(batch));
            Rejected(() => other.Freeze(scan, scan.Items));
            execution.Authorize(batch);
            Rejected(() => execution.Authorize(batch));
            Rejected(() => execution.Freeze(scan, scan.Items));
            Rejected(() => other.Execute(batch, default));
            execution.Discard(batch);
            Rejected(() => execution.Execute(batch, default));
            Same(before, Snapshot(s, "03-after", paths));
        });

        Test("stop after one and simultaneous repeat", () =>
        {
            var s = new Samples();
            var paths = Enumerable.Range(0, 4).Select(i => s.Add($@"Temp\{i}.tmp")).ToArray();
            var scan = s.Engine.Scan();
            var batch = s.Engine.Freeze(scan, scan.Items);
            var before = Snapshot(s, "06-before", paths);
            using var cts = new CancellationTokenSource();
            var r = s.Engine.ConfirmAndRun(batch, cts.Token, new Callback(_ =>
            {
                Rejected(() => s.Engine.ConfirmAndRun(batch, default));
                cts.Cancel();
            })).Summary;
            Check(r.Selected == r.Succeeded + r.Skipped + r.Failed + r.Pending && r.Pending == 3 && r.Succeeded == 1);
            Check(paths.Count(File.Exists) == 3);
            before.Remove(Path.GetRelativePath(s.Root, batch.Items[0].Path));
            Same(before, Snapshot(s, "06-after", paths));
        });

        Test("missing directory, invalid protection data and I/O error", () =>
        {
            var s = new Samples();
            Check(s.Engine.Scan().Items.Count == 0);
            var file = s.Add(@"Temp\safe.tmp");
            var store = new Storage(s.Root);
            store.Save(Settings.Default);
            var engine = new FixtureSession(s.Root, () => store.Load().ProtectedPaths, new FixedClock());
            var scan = engine.Scan();
            var batch = engine.Freeze(scan, scan.Items);
            File.WriteAllText(Path.Combine(s.Root, "ClearMind", "settings.json"), "{");
            var report = engine.ConfirmAndRun(batch, default);
            Check(report.Summary.Skipped == 1 && File.Exists(file));
        });

        Test("read-only launch flag and unsupported commands", () =>
        {
            var s = new Samples();
            var path = s.Add(@"Temp\keep.tmp");
            var window = new MainWindow(s.Root);
            window.Start(["--delete", path]);
            Check(window.Heading.Text == "工具箱" && File.Exists(path));
            var scan = s.Engine.Scan();
            window.Model.Scan = scan;
            window.Model.PreviewOnly = true;
            window.Navigation.Children.OfType<System.Windows.Controls.RadioButton>().ElementAt(1).IsChecked = true;
            Capture(window, "preview");
            Check(!Find<System.Windows.Controls.Button>(window.Footer).Any());
            Check(Find<System.Windows.Controls.CheckBox>(window.Body).All(box => !box.IsEnabled));
        });
    }
}
