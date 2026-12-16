using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClearMind.Core;

namespace ClearMind.Tests;

// WPF schedules OnStartup when the first DispatcherFrame runs. Share only resources,
// leaving the product mutex and launch sequence exclusively to the package under test.
internal sealed class ResourceHost : App
{
    protected override void OnStartup(StartupEventArgs e) { }
}

internal sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => Now;
    internal static readonly DateTimeOffset Now = new(2026, 3, 12, 12, 0, 0, TimeSpan.Zero);
}

internal sealed class Samples
{
    internal readonly string Root = Path.Combine(Program.Artifacts, Guid.NewGuid().ToString("N"));
    internal string Temp => Path.Combine(Root, "Temp");
    internal string Dumps => Path.Combine(Root, "CrashDumps");
    internal string[] Protected = [];
    internal readonly FixtureSession Engine;
    internal Samples()
    {
        Directory.CreateDirectory(Root);
        Engine = new(Root, () => Protected, new FixedClock());
    }
    internal string Add(string name, int days = 15, int seconds = 0, string text = "fixture")
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, FixedClock.Now.AddDays(-days).AddSeconds(seconds).UtcDateTime);
        return path;
    }
    internal static string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
}

internal static partial class Program
{
    internal static string Artifacts = Path.GetFullPath(Path.Combine("artifacts", "tests"));
    private static int passed, failed;

    [STAThread]
    public static int Main(string[] args)
    {
        Directory.CreateDirectory(Artifacts);
        if (args is ["--estimate"])
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var storage = new Storage(local);
            var scan = new Cleaner(new LocalContext(local, () => storage.Load().ProtectedPaths)).Scan();
            foreach (var rule in Catalog.Rules)
            {
                var matches = scan.Items.Where(i => i.Rule == rule).ToArray();
                Console.WriteLine($"{rule.Folder}: {matches.Length} / {matches.Sum(i => i.Metadata.Allocated)} bytes");
            }
            Console.WriteLine($"Examined {scan.Examined}, issues {scan.Issues.Count}");
            return 0;
        }
        var app = new ResourceHost { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        Test("default launch", () =>
        {
            var s = new Samples();
            var window = new MainWindow(s.Root);
            window.Start([]);
            Check(window.Heading.Text == "工具箱" && !Directory.Exists(Path.Combine(s.Root, "ClearMind")));
            Capture(window, "home");
            window.Body.Children.RemoveAt(0);
            window.Body.Children.Insert(0, MainWindow.DiskCard("C:", 512L << 30, 64L << 30));
            Capture(window, "example");
        });
        Test("exact age and future", () =>
        {
            var s = new Samples();
            var temp = s.Add(@"Temp\ok.TMP", 14);
            var dump = s.Add(@"CrashDumps\ok.dmp", 30);
            s.Add(@"Temp\early.tmp", 14, 1);
            s.Add(@"CrashDumps\early.dmp", 30, 1);
            s.Add(@"Temp\future.tmp", -1);
            s.Add(@"CrashDumps\future.dmp", -1);
            var result = s.Engine.Scan();
            Check(result.Items.Count == 2 && result.Items.Select(x => x.Path).ToHashSet().SetEquals([temp, dump]),
                string.Join(", ", result.Issues) + $" / got {result.Items.Count} of {result.Examined}");
            Check(result.Items.All(i => s.Engine.Inspect(i.Path).Verdict.Eligible));
            Check(result.Rejected.Count == 4 && result.Rejected.Count(i => i.File.Verdict.Reason!.Contains("未来")) == 2);
        });
        Test("boundary and protections", () =>
        {
            var s = new Samples();
            var outside = s.Add(@"outside\bad.tmp");
            var nested = s.Add(@"Temp\child\bad.tmp");
            var keep = s.Add(@"Temp\protected.tmp");
            s.Protected = [keep.ToUpperInvariant(), s.Dumps];
            s.Add(@"Temp\bad.tmp.txt");
            s.Add(@"CrashDumps\bad.dmp", 40);
            var good = s.Add(@"Temp\also-protected.tmp");
            Check(s.Engine.Scan().Items.Single().Path == good);
            Check(!s.Engine.Inspect(keep).Verdict.Eligible && !s.Engine.Inspect(outside).Verdict.Eligible && !s.Engine.Inspect(nested).Verdict.Eligible);
        });
        Test("hard links", () =>
        {
            var s = new Samples();
            var p = s.Add(@"Temp\link.tmp");
            Check(CreateHardLinkW(Path.Combine(s.Root, "elsewhere"), p, IntPtr.Zero));
            Check(s.Engine.Scan().Items.Count == 0 && !s.Engine.Inspect(p).Verdict.Eligible);
        });
        Test("read-only top 20 and inspection", () =>
        {
            var s = new Samples();
            for (int i = 0; i < 35; i++) s.Add(@$"files\sub\{i}.bin", text: new string('a', i));
            var iso = s.Add(@"files\test.iso", text: new string('x', 41));
            var before = Samples.Hash(iso);
            var a = Analyzer.Walk(s.Root, default);
            Check(!a.Stopped && a.Count == 36 && a.Top.Count == 20 && a.Top[0].Path == iso && a.Top[^1].Length == 16);
            var v = s.Engine.Inspect(iso).Verdict;
            Check(v.Title == "光盘镜像" && !v.Eligible && !s.Engine.Inspect(a.Top[1].Path).Verdict.Eligible);
            Check(Samples.Hash(iso) == before);
            Check(Analyzer.Walk(s.Root, new CancellationToken(true)).Stopped);
        });
        Test("private history and settings", () =>
        {
            var s = new Samples();
            var file = s.Add(@"Temp\protected.tmp");
            var storage = new Storage(s.Root);
            storage.Save(new(true, [file]));
            Check(storage.Load().ProtectedPaths.Single() == file);
            Summary summary = new(DateTimeOffset.Now, Catalog.Version, 1, 0, 1, 0, 0, 0, null);
            storage.Append(summary);
            Check(storage.List().Single() == summary);
            Check(!File.ReadAllText(Path.Combine(s.Root, "ClearMind", "history.json")).Contains("protected"));
            storage.Save(new(false, [file]));
            storage.ClearHistory();
            storage.Append(summary);
            Check(new Storage(s.Root).List().Count == 0 && File.Exists(file));
        });
        MoreTests();
        ExtraChecks(args);
        WorkflowChecks();
        TempReviewChecks();
        ReadOnlyChecks(args);
        PackageChecks(args);
        Console.WriteLine($"Passed {passed}, failed {failed}");
        return failed == 0 ? 0 : 1;
    }

    static partial void MoreTests();

    internal static void Check(bool value, string message = "unexpected result")
    {
        if (!value) throw new Exception(message);
    }

    private static void Test(string name, Action test)
    {
        try { test(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + " " + ex); }
    }

    private static void Capture(Window window, string name)
    {
        var width = (int)window.Width;
        var height = (int)window.Height;
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(Artifacts, name + ".png"));
        png.Save(file);
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateHardLinkW(string newPath, string existing, IntPtr security);
}
