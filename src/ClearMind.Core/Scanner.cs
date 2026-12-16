namespace ClearMind.Core;

internal sealed record Entry(string Path, Rule Rule, Stamp Metadata, FileId Parent, Verdict Verdict);
internal sealed record Inspection(string Path, Stamp? Metadata, Verdict Verdict, bool IsDirectory = false, Rule? TempRule = null);
internal sealed record Rejection(Rule Group, Inspection File);
internal sealed record ScanResult(DateTime Started, IReadOnlyList<Entry> Items, IReadOnlyList<Rejection> Rejected,
                                  IReadOnlyList<string> Issues, FileId? TempRoot = null)
{
    internal bool IsTemp => TempRoot.HasValue;
    internal long MeasuredBytes => Items.Sum(e => e.Metadata.Allocated) + Rejected.Sum(e => e.File.Metadata?.Allocated ?? 0);
    internal int Examined => Items.Count + Rejected.Count;
    internal int Skipped => Rejected.Count;
}
internal sealed record ProgressInfo(int Examined, int Skipped, long Bytes = 0);

internal interface IFileSource
{
    string Root { get; }
    ScanResult Scan(CancellationToken token, IProgress<ProgressInfo>? progress);
    Inspection Inspect(string input);
    Analysis Analyze(string folder, CancellationToken token, IProgress<ProgressInfo>? progress);
    void Invalidate();
}

internal sealed partial class Cleaner(LocalContext context) : IFileSource
{
    internal LocalContext Context => context;
    public string Root => context.Root;
    private readonly object gate = new();
    private ScanResult? current;
    private int generation;

    public void Invalidate()
    {
        lock (gate) { current = null; generation++; }
    }

    internal void RequireCurrent(ScanResult source, bool consume = false)
    {
        lock (gate)
        {
            if (current == null || !ReferenceEquals(source, current)) throw new InvalidOperationException();
            if (consume) { current = null; generation++; }
        }
    }

    public ScanResult Scan(CancellationToken token = default, IProgress<ProgressInfo>? progress = null)
    {
        int session;
        lock (gate) { current = null; session = ++generation; }
        var started = context.Clock.GetUtcNow().UtcDateTime;
        var exclusions = context.Protections();
        var results = new List<Entry>();
        var rejected = new List<Rejection>();
        var issues = new List<string>();
        long bytes = 0;
        foreach (var rule in Catalog.Rules)
        {
            token.ThrowIfCancellationRequested();
            var folder = Path.Combine(Root, rule.Folder);
            int first = results.Count;
            try
            {
                using var guard = new LocalFiles.DirectoryGuard(folder);
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                {
                    token.ThrowIfCancellationRequested();
                    var inspected = ReadOne(file.FullName, guard.Id, started, exclusions, file.Attributes, token);
                    if (inspected is { Metadata: { } stamp, Verdict.Eligible: true })
                    {
                        results.Add(new(inspected.Path, rule, stamp, guard.Id, inspected.Verdict));
                        bytes += stamp.Allocated;
                    }
                    else rejected.Add(new(rule, inspected));
                    int count = results.Count + rejected.Count;
                    if (count % 64 == 0) progress?.Report(new(count, rejected.Count, bytes));
                }
            }
            catch (Exception ex) when (LocalFiles.Expected(ex))
            {
                var why = LocalFiles.Reason(ex);
                issues.Add($"{rule.Folder} · {why}");
                foreach (var e in results.Skip(first))
                {
                    bytes -= e.Metadata.Allocated;
                    rejected.Add(new(rule, new(e.Path, e.Metadata, Catalog.Unavailable(e.Path, why))));
                }
                results.RemoveRange(first, results.Count - first);
            }
        }
        token.ThrowIfCancellationRequested();
        results.Sort((a, b) => b.Metadata.Allocated != a.Metadata.Allocated
            ? b.Metadata.Allocated.CompareTo(a.Metadata.Allocated) : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        var scan = new ScanResult(started, results.AsReadOnly(), rejected.AsReadOnly(), issues.AsReadOnly());
        lock (gate) if (generation == session) current = scan;
        return scan;
    }

    private Inspection ReadOne(string input, FileId parent, DateTime at, string[] exclusions, FileAttributes attributes, CancellationToken token = default)
    {
        try
        {
            var path = LocalFiles.Normalize(input);
            if ((attributes & (LocalFiles.Indirect | FileAttributes.Device)) != 0)
                return new(path, null, Catalog.Unavailable(path, LocalFiles.UnsafeKind(attributes)));
            if (attributes.HasFlag(FileAttributes.Directory))
                return new(path, null, Catalog.Unavailable(path, "这是文件夹，请改用空间分析。"), true);
            using var handle = LocalFiles.OpenFile(path);
            var stamp = LocalFiles.Read(handle);
            if (parent.Volume != stamp.Id.Volume) throw new LocalFiles.BoundaryException("文件与目录位于不同卷");
            var verdict = Catalog.Explain(Root, path, stamp, at, exclusions);
            if (verdict.Eligible && !LocalFiles.Stable(handle, stamp, token))
                return new(path, stamp, Catalog.Unavailable(path, "无法取得稳定的文件状态，请稍后重新扫描"));
            return new(path, stamp, verdict);
        }
        catch (Exception ex) when (LocalFiles.Expected(ex))
        {
            return new(input, null, Catalog.Unavailable(input, LocalFiles.Reason(ex)));
        }
    }

    public Inspection Inspect(string input)
    {
        try
        {
            var path = LocalFiles.Normalize(input);
            using var guard = new LocalFiles.DirectoryGuard(Path.GetDirectoryName(path) ?? path);
            var now = context.Clock.GetUtcNow().UtcDateTime;
            var exclusions = context.Protections();
            var detail = ReadOne(path, guard.Id, now, exclusions, File.GetAttributes(path));
            if (detail.Metadata is not { } stamp || !TempPolicy.Contains(Root, path)) return detail;
            var group = TempPolicy.AncestorBlock(Root, Path.GetDirectoryName(path)!, exclusions) ?? TempPolicy.Classify(Root, path, stamp, now, exclusions);
            return detail with { TempRule = group };
        }
        catch (Exception ex) when (LocalFiles.Expected(ex))
        {
            return new(input, null, Catalog.Unavailable(input, LocalFiles.Reason(ex)));
        }
    }

    public Analysis Analyze(string folder, CancellationToken token, IProgress<ProgressInfo>? progress) =>
        Analyzer.Walk(folder, token, progress);
}
