using ClearMind.Core;

namespace ClearMind;

// Included only by -p:DemoMode=true. Simulated paths and summaries stay in memory.
internal sealed class DemoSource : IFileSource, IRecordStore
{
    private const long MB = 1L << 20;
    private readonly DateTime at = new(2026, 3, 15, 12, 0, 0, DateTimeKind.Utc);
    public string Root => @"C:\Users\Demo\AppData\Local";
    private Settings settings = Settings.Default;
    private readonly List<Summary> history = [];
    private readonly Dictionary<string, Stamp> stamps = new(StringComparer.OrdinalIgnoreCase);
    private readonly FileId directory = new(1, 1, 1);

    internal DemoSource()
    {
        Add(Path.Combine(Root, "Temp", "setup-cache.tmp"), 384, 35);
        Add(Path.Combine(Root, "Temp", "update.tmp"), 256, 25);
        Add(Path.Combine(Root, "Temp", "editing.tmp"), 12, 1);
        Add(Path.Combine(Root, "CrashDumps", "example.dmp"), 900, 45);
        Add(@"D:\Downloads\Win11_x64.iso", 5940, 90);
        Add(@"D:\Downloads\安装包\工具.msi", 1250, 70);
        Add(@"D:\Downloads\视频素材\样片.mp4", 860, 42);
    }

    private void Add(string path, long mb, int days)
    {
        var time = at.AddDays(-days).ToFileTimeUtc();
        stamps[path] = new(new(1, (ulong)stamps.Count + 2, 0), mb * MB, time, time, time, FileAttributes.Normal, 1, mb * MB);
    }

    public void Invalidate() { }
    public ScanResult Scan(CancellationToken token, IProgress<ProgressInfo>? progress)
    {
        var items = new List<Entry>();
        var rejected = new List<Rejection>();
        foreach (var (path, stamp) in stamps)
        {
            token.ThrowIfCancellationRequested();
            if (Catalog.Match(Root, path) is not { } rule) continue;
            var file = Inspect(path);
            if (file.Verdict.Eligible) items.Add(new(path, rule, stamp, directory, file.Verdict));
            else rejected.Add(new(rule, file));
        }
        return new(at, items.AsReadOnly(), rejected.AsReadOnly(), []);
    }

    public Inspection Inspect(string input) => stamps.TryGetValue(input, out var stamp)
        ? new(input, stamp, Catalog.Explain(Root, input, stamp, at, []))
        : new("演示样本", null, Catalog.Unavailable("示例", "演示版只查看内置样本"));

    public Analysis Analyze(string folder, CancellationToken token, IProgress<ProgressInfo>? progress)
    {
        var files = stamps.Where(s => s.Key.StartsWith(@"D:\", StringComparison.Ordinal))
            .Select(s => new LargeFile(s.Key, s.Value.Length, s.Value.LastWrite.ToLocalTime())).ToArray();
        return new(@"D:\Downloads", [new(@"D:\Downloads\安装包", 1250 * MB, 1),
            new(@"D:\Downloads\视频素材", 860 * MB, 1)], files, files.Length, new(0, 0, 0, 0),
            files.Sum(f => f.Length), false, []);
    }

    public Settings Load() => settings;
    public void Save(Settings value) => settings = value;
    public List<Summary> List() => history.ToList();
    public void Append(Summary value) { if (settings.KeepHistory) history.Insert(0, value); }
    public void ClearHistory() => history.Clear();
}
