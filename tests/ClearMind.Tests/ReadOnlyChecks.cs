using ClearMind.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ClearMind.Tests;

internal static partial class Program
{
    private static void ReadOnlyChecks(string[] args)
    {
        Test("07 | folder totals, top 20, row inspection, WPF file drop and directory guidance", () =>
        {
            var s = new Samples();
            var iso = s.Add(@"Videos\movie.iso", text: new string('x', 8192));
            var sub = s.Add(@"Videos\A\B\intro.mp4", text: new string('x', 1000));
            var big = s.Add(@"download.zip", text: new string('d', 5000));
            var sample = new List<string> { iso, sub, big };
            for (int i = 0; i < 30; i++) sample.Add(s.Add(@$"Project\bin\{i}.log", text: new string('e', 400)));
            var before = Snapshot(s, "07-before", sample.ToArray());
            InWindow(s, w =>
            {
                void ReadOnly()
                {
                    Check(w.Model.Scan == null && w.Model.Chosen.Count == 0 && w.Footer.Children.Count == 0);
                    Check(!Find<Button>(w).Any(b => b.Content?.ToString() is { } c && (c.Contains("删除") || c.Contains("清理"))));
                }
                w.AnalyzeFolder(s.Root);
                Ready(w);
                var a = w.Model.Analysis!;
                Check(a.Count == 33 && a.Top.Count == 20 && a.Top[0].Path == iso && a.Bytes == 26192);
                Check(a.Folders is [{ Count: 30, Length: 12000 }, { Count: 2, Length: 9192 }]);
                Check(Find<Button>(w.Body).Count(b => Equals(b.Content, "在资源管理器中显示")) == 2);
                ReadOnly();
                Click(GetButton(w.Body, "大文件 Top 20"));
                w.UpdateLayout();
                ReadOnly();
                Check(Find<Button>(w.Body).Count(b => Equals(b.Content, "鉴定此文件")) == 20);
                Click(GetButton(w.Body, "鉴定此文件"));
                Ready(w);
                Check(w.Model.Inspection?.Path == iso && w.Model.Inspection.Verdict.Title == "光盘镜像");
                void Drop(string path)
                {
                    var data = new DataObject();
                    data.SetData(DataFormats.FileDrop, new string[] { path });
                    w.HandleDrop(data);
                    Ready(w);
                    ReadOnly();
                    Check(w.Model.Inspection?.Path == path);
                }
                Drop(big);
                Drop(iso);
                Check(w.Model.Inspection?.Verdict is { Kind: "解释规则", Eligible: false });
                Check(Find<TextBlock>(w.Body).Any(t => t.Text.Contains(Catalog.Version)));
                Drop(Path.GetDirectoryName(iso)!);
                Check(w.Model.Inspection!.IsDirectory && GetButton(w.Body, "分析此文件夹").IsEnabled);
            }, "--page", "analyze");
            Same(before, Snapshot(s, "07-after", sample.ToArray()));
        });

        Test("10 | complete fixture parity for accepted and rejected rows, shortcut, protections and explanation rules", () =>
        {
            var s = new Samples();
            var paths = new List<string>();
            string Add(string name, int days = 40)
            {
                var path = s.Add(name, days);
                paths.Add(path);
                return path;
            }
            Add(@"Temp\candidate.TMP", 14);
            Add(@"CrashDumps\candidate.dmp", 30);
            Add(@"Temp\recent.tmp", 8);
            Add(@"CrashDumps\future.dmp", -2);
            Add(@"Temp\code.cs.tmp");
            Add(@"Temp\save.sav.tmp");
            Add(@"Temp\pyvenv.cfg.tmp");
            Add(@"Temp\backup.iso.tmp");
            Add(@"Temp\example.iso");
            Add(@"Temp\install.msi");
            Add(@"Temp\pagefile.sys");
            Add(@"Temp\hiberfil.sys");
            Add(@"Temp\drive.vhdx");
            Add(@"Temp\unknown.xyz");
            Add(@"Temp\candidate.tmp.lnk");
            Add(@"Temp\project.url");
            var attr = Add(@"Temp\special.tmp");
            File.SetAttributes(attr, FileAttributes.System);
            var hard = Add(@"Temp\linked.tmp");
            Check(CreateHardLinkW(Path.Combine(s.Root, "link"), hard, IntPtr.Zero));
            var before = Snapshot(s, "10-before", paths.ToArray());
            var scan = s.Engine.Scan();
            Check(scan.Examined == paths.Count && scan.Items.Count == 2 && scan.Rejected.Count == paths.Count - 2);
            var verdicts = scan.Items.Select(i => (i.Path, i.Verdict))
                .Concat(scan.Rejected.Select(r => (r.File.Path, r.File.Verdict))).ToDictionary(i => i.Path, i => i.Verdict);
            foreach (var path in paths)
            {
                var actual = s.Engine.Inspect(path);
                Check(actual.Verdict == verdicts[path] && actual.Path == path, Path.GetFileName(path));
            }
            Verdict For(string file) => verdicts[Path.Combine(s.Temp, file)];
            Check(For("pagefile.sys").Title == "系统分页文件" && For("hiberfil.sys").Title == "系统休眠文件");
            Check(For("code.cs.tmp").Kind == "保护规则" && For("save.sav.tmp").Kind == "保护规则");
            Check(For("pyvenv.cfg.tmp").Kind == "保护规则" && For("candidate.tmp.lnk").Title == "快捷方式");
            Check(For("unknown.xyz").Title == "无法判断用途，建议保留" && For("drive.vhdx").Title == "虚拟磁盘");
            Check(For("backup.iso.tmp").Kind == "解释规则" && For("install.msi").Kind == "解释规则");
            Check(For("linked.tmp").Reason!.Contains("硬链接"));
            Same(before, Snapshot(s, "10-after", paths.ToArray()));
            File.SetAttributes(attr, FileAttributes.Normal);
            Check(s.Engine.Inspect(s.Add(@"work\node_modules\mod\index.js")).Verdict.Title == "开发依赖目录");
            Check(s.Engine.Inspect(s.Add(@"work\.venv\Scripts\tool.exe")).Verdict.Kind == "保护规则");
        });

        Test("11 | real NTFS offline attribute, recall flags and unchanged local neighbors", () =>
        {
            var s = new Samples();
            var remote = s.Add(@"Temp\cloud.tmp");
            var normal = s.Add(@"Temp\ordinary.tmp");
            File.SetAttributes(remote, FileAttributes.Offline);
            try
            {
                var result = Analyzer.Walk(s.Root, default);
                Check(result.Reasons.Online == 1 && result.Skipped == 1 && result.Top.Single().Path == normal);
                Check(s.Engine.Scan().Items.Single().Path == normal && !s.Engine.Inspect(remote).Verdict.Eligible);
                Check(File.GetAttributes(remote).HasFlag(FileAttributes.Offline));
                Check(LocalFiles.IsCloud((FileAttributes)0x40000) && LocalFiles.IsCloud((FileAttributes)0x400000));
            }
            finally { File.SetAttributes(remote, FileAttributes.Normal); }
        });

        Test("navigation | known startup destinations never trigger a scan or deletion", () =>
        {
            var s = new Samples();
            foreach (var (name, title) in new[] { ("home","工具箱"), ("clean","磁盘清理"), ("analyze","空间分析"),
                ("inspect","文件鉴定"), ("history","清理记录"), ("settings","设置") })
            {
                var win = new MainWindow(s.Root);
                win.Start(["--page", name]);
                Check(win.Model.Heading == title && win.Model.Scan == null && !win.Model.CanReview);
                win.Close();
            }
        });

        if (args.Contains("--stress")) Test("M3 | 100000 real files, WPF continues pumping, stop leaves a partial ranking", Stress);
    }

    private static void Stress()
    {
        var s = new Samples();
        for (int folder = 0; folder < 100; folder++)
        {
            var path = Directory.CreateDirectory(Path.Combine(s.Root, $"d{folder:000}")).FullName;
            for (int n = 0; n < 1000; n++)
            {
                using var handle = File.OpenHandle(Path.Combine(path, $"{n}.bin"), FileMode.CreateNew, FileAccess.Write);
            }
        }
        using var cancel = new CancellationTokenSource();
        var partial = Analyzer.Walk(s.Root, cancel.Token, new Callback(p => { if (p.Examined >= 4096) cancel.Cancel(); }));
        Check(partial.Stopped && partial.Count is >= 4096 and < 100000 && partial.Top.Count == 20 && partial.Folders.Count > 0);
        InWindow(s, w =>
        {
            int ticks = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2) };
            timer.Tick += (_, _) => { if (!w.Navigation.IsEnabled) ticks++; };
            timer.Start();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            w.AnalyzeFolder(s.Root);
            PumpUntil(() => w.Navigation.IsEnabled, 120);
            timer.Stop();
            var a = w.Model.Analysis!;
            Console.WriteLine($"Stress: {a.Count} files, {watch.ElapsedMilliseconds} ms, {ticks} dispatcher ticks, {partial.Count} retained on stop.");
            Check(a.Count == 100000 && a.Folders.Count == 100 && a.Top.Count == 20 && !a.Stopped && a.Skipped == 0 && ticks > 0);
            w.AnalyzeFolder(s.Root);
            w.UpdateLayout();
            Click(GetButton(w.Actions, "停止"));
            Ready(w);
            Check(w.Model.Analysis!.Stopped && Find<TextBlock>(w.Body).Any(t => t.Text.Contains("未完成")));
        }, "--page", "analyze");
    }
}
