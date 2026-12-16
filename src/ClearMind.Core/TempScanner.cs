namespace ClearMind.Core;

internal sealed partial class Cleaner
{
    internal ScanResult ScanTemp(CancellationToken token = default, IProgress<ProgressInfo>? progress = null)
    {
        int session;
        lock (gate) { current = null; session = ++generation; }
        token.ThrowIfCancellationRequested();
        var at = context.Clock.GetUtcNow().UtcDateTime;
        var exclusions = context.Protections();
        var folder = TempPolicy.Folder(Root);
        var items = new List<Entry>();
        var blocked = new List<Rejection>();
        var pending = new Stack<string>();
        var seen = new HashSet<FileId>();
        var visited = new HashSet<FileId>();
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        FileId rootId = default;
        long bytes = 0;
        int reported = 0;

        void Reject(string path, Rule rule, string? reason = null, Stamp? metadata = null, bool directory = false) =>
            blocked.Add(new(rule, new(path, metadata, TempPolicy.Explain(rule, reason), directory, rule)));

        void Examine(FileSystemInfo entry, FileId parent)
        {
            var path = entry.FullName;
            try
            {
                if (LocalFiles.Covered(path, exclusions))
                {
                    Reject(path, TempPolicy.Excluded, directory: entry is DirectoryInfo);
                    return;
                }
                if ((entry.Attributes & LocalFiles.Indirect) != 0)
                {
                    Reject(path, TempPolicy.Links, LocalFiles.UnsafeKind(entry.Attributes), directory: entry is DirectoryInfo);
                    return;
                }
                if (!TempPolicy.Contains(Root, path)) { Reject(path, TempPolicy.Unverified); return; }
                if (entry is DirectoryInfo)
                {
                    if (TempPolicy.DirectoryBlock(path, entry.Attributes, exclusions) is { } protect)
                        Reject(path, protect, directory: true);
                    else pending.Push(path);
                    return;
                }
                using var file = LocalFiles.OpenFile(path);
                var stamp = LocalFiles.Read(file);
                if (stamp.Id.Volume != parent.Volume) { Reject(path, TempPolicy.Unverified, "文件与目录不在同一卷"); return; }
                if (!seen.Add(stamp.Id)) { Reject(path, TempPolicy.Unverified, "同一文件已统计，未重复计入"); return; }
                var rule = TempPolicy.Classify(Root, path, stamp, at, exclusions);
                bytes += stamp.Allocated;
                if (rule.Level == Risk.Blocked) Reject(path, rule, metadata: stamp);
                else if (!LocalFiles.Stable(file, stamp, token))
                    Reject(path, TempPolicy.Unverified, "文件状态不稳定，请稍后重扫", stamp);
                else items.Add(new(path, rule, stamp, parent, TempPolicy.Explain(rule)));
            }
            catch (Exception ex) when (LocalFiles.Expected(ex))
            {
                Reject(path, TempPolicy.Unverified, LocalFiles.Reason(ex), directory: entry is DirectoryInfo);
            }
        }

        try
        {
            using var temp = new LocalFiles.DirectoryGuard(folder);
            rootId = temp.Id;
            pending.Push(folder);
            while (pending.TryPop(out var next))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using var guard = new LocalFiles.DirectoryGuard(next);
                    if (guard.Id.Volume != rootId.Volume || !visited.Add(guard.Id))
                    {
                        Reject(next, TempPolicy.Unverified, "跨卷或重复目录", directory: true);
                        continue;
                    }
                    var rule = TempPolicy.AncestorBlock(Root, next, exclusions);
                    if (rule != null) { Reject(next, rule, directory: true); continue; }
                    foreach (var entry in new DirectoryInfo(next).EnumerateFileSystemInfos("*", options))
                    {
                        token.ThrowIfCancellationRequested();
                        Examine(entry, guard.Id);
                        int count = items.Count + blocked.Count;
                        if (count - reported >= 64)
                        {
                            progress?.Report(new(count, blocked.Count, bytes));
                            reported = count;
                        }
                    }
                }
                catch (Exception ex) when (LocalFiles.Expected(ex))
                {
                    Reject(next, TempPolicy.Unverified, LocalFiles.Reason(ex), directory: true);
                }
            }
        }
        catch (Exception ex) when (LocalFiles.Expected(ex))
        {
            Reject(folder, TempPolicy.Unverified, LocalFiles.Reason(ex), directory: true);
        }
        token.ThrowIfCancellationRequested();
        items.Sort((a, b) => b.Metadata.Allocated.CompareTo(a.Metadata.Allocated));
        blocked.Sort((a, b) => Nullable.Compare(b.File.Metadata?.Allocated, a.File.Metadata?.Allocated));
        var scan = new ScanResult(at, items.AsReadOnly(), blocked.AsReadOnly(), [], rootId);
        lock (gate) if (generation == session) current = scan;
        return scan;
    }
}
