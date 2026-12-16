namespace ClearMind.Core;

internal sealed record Entry(string Path, Rule Rule, Stamp Metadata, FileId Parent);
internal sealed record Inspection(string Path, Stamp? Metadata, Verdict Verdict);
internal sealed record ScanResult(DateTime Started, IReadOnlyList<Entry> Items, int Examined, int Skipped, IReadOnlyList<string> Issues);
internal sealed record ProgressInfo(int Examined, int Skipped, long Bytes = 0);

internal sealed partial class Cleaner
{
    internal string Root { get; }
    private readonly Func<string[]> protections;
    private readonly TimeProvider clock;
    private readonly object gate = new();
    private ScanResult? current;
    private int generation;

    internal Cleaner(string root, Func<string[]> protections, TimeProvider? clock = null)
    {
        Root = LocalFiles.Normalize(root);
        this.protections = protections;
        this.clock = clock ?? TimeProvider.System;
    }

    internal void Invalidate()
    {
        lock (gate) { current = null; prepared = null; generation++; }
    }

    internal ScanResult Scan(CancellationToken token = default, IProgress<ProgressInfo>? progress = null)
    {
        int session;
        lock (gate) { current = null; prepared = null; session = ++generation; }
        var started = clock.GetUtcNow().UtcDateTime;
        var exclusions = protections();
        var results = new List<Entry>();
        var issues = new List<string>();
        int examined = 0, skipped = 0;
        foreach (var rule in Catalog.Rules)
        {
            token.ThrowIfCancellationRequested();
            var folder = Path.Combine(Root, rule.Folder);
            try
            {
                using var guard = new LocalFiles.DirectoryGuard(folder);
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                {
                    token.ThrowIfCancellationRequested();
                    if (examined++ % 64 == 0) progress?.Report(new(examined, skipped));
                    if (Catalog.Match(Root, file.FullName) != rule || (file.Attributes & LocalFiles.Indirect) != 0) { skipped++; continue; }
                    try
                    {
                        var path = LocalFiles.Normalize(file.FullName);
                        using var handle = LocalFiles.OpenFile(path);
                        var stamp = LocalFiles.Read(handle);
                        if (stamp.Id.Volume == guard.Id.Volume && Catalog.Explain(Root, path, stamp, started, exclusions).Eligible)
                            results.Add(new(path, rule, stamp, guard.Id));
                        else skipped++;
                    }
                    catch (Exception ex) when (LocalFiles.Expected(ex)) { skipped++; }
                }
            }
            catch (Exception ex) when (LocalFiles.Expected(ex))
            {
                issues.Add($"{rule.Folder} · {LocalFiles.Reason(ex)}");
                results.RemoveAll(entry => entry.Rule == rule);
            }
        }
        token.ThrowIfCancellationRequested();
        results.Sort((a, b) => b.Metadata.Length.CompareTo(a.Metadata.Length));
        var scan = new ScanResult(started, results.AsReadOnly(), examined, skipped, issues.AsReadOnly());
        lock (gate) if (generation == session) current = scan;
        return scan;
    }

    internal Inspection Inspect(string input)
    {
        try
        {
            var path = LocalFiles.Normalize(input);
            using var guard = new LocalFiles.DirectoryGuard(Path.GetDirectoryName(path)!);
            using var handle = LocalFiles.OpenFile(path);
            var stamp = LocalFiles.Read(handle);
            var result = Catalog.Explain(Root, path, stamp, clock.GetUtcNow().UtcDateTime, protections());
            return new(path, stamp, result);
        }
        catch (Exception ex) when (LocalFiles.Expected(ex))
        {
            return new(input, null, new("无法鉴定", "仅支持可访问的本机普通文件。", LocalFiles.Reason(ex),
                "无法判断删除影响，建议保留。", "未加入清理清单。", false));
        }
    }
}
