namespace ClearMind.Core;

internal sealed record LargeFile(string Path, long Length, DateTime Modified);
internal sealed record FolderSize(string Path, long Length, int Count);
internal sealed record SkipCounts(int Denied, int Online, int Links, int Other)
{
    internal int Total => Denied + Online + Links + Other;
}
internal sealed record Analysis(string Folder, IReadOnlyList<FolderSize> Folders, IReadOnlyList<LargeFile> Top,
    int Count, SkipCounts Reasons, long Bytes, bool Stopped, IReadOnlyList<string> Issues)
{
    internal int Skipped => Reasons.Total;
}

internal static class Analyzer
{
    private sealed class Subtree(string path)
    {
        public string Path => path;
        public long Bytes;
        public int Count;
        public bool Visited;
    }

    internal static Analysis Walk(string input, CancellationToken token, IProgress<ProgressInfo>? progress = null)
    {
        var root = LocalFiles.Normalize(input);
        var pending = new Stack<(string Path, Subtree? Owner)>();
        var totals = new List<Subtree>();
        var top = new PriorityQueue<LargeFile, long>();
        var issues = new List<string>();
        int count = 0, denied = 0, online = 0, links = 0, other = 0;
        long bytes = 0, lastUpdate = Environment.TickCount64 - 200;
        int lastCount = 0;
        void Skip(string path, string reason)
        {
            if (reason.Contains("访问权限")) denied++;
            else if (reason.Contains("仅在线")) online++;
            else if (reason.Contains("重解析点")) links++;
            else other++;
            if (issues.Count < 30) issues.Add($"{reason}  ·  {path}");
        }
        void Notify()
        {
            if (progress == null || (Environment.TickCount64 - lastUpdate < 100 && count - lastCount < 4096)) return;
            lastCount = count;
            progress.Report(new(count, denied + online + links + other, bytes));
            lastUpdate = Environment.TickCount64;
        }
        pending.Push((root, null));
        while (!token.IsCancellationRequested && pending.TryPop(out var work))
        {
            try
            {
                using var guard = new LocalFiles.DirectoryGuard(work.Path, allowLocalCloudFolders: true);
                var owner = work.Owner;
                // Read attributes and length out of directory enumeration. Never open file data.
                foreach (var entry in new DirectoryInfo(work.Path).EnumerateFileSystemInfos())
                {
                    if (token.IsCancellationRequested) break;
                    Notify();
                    if (token.IsCancellationRequested) break;
                    try
                    {
                        if (owner != null) owner.Visited = true;
                        var attributes = entry.Attributes;
                        if (LocalFiles.IsCloud(attributes) || attributes.HasFlag(FileAttributes.Device) ||
                            (entry is not DirectoryInfo && attributes.HasFlag(FileAttributes.ReparsePoint)))
                        {
                            Skip(entry.FullName, LocalFiles.UnsafeKind(attributes));
                            continue;
                        }
                        if (entry is DirectoryInfo subdirectory)
                        {
                            var first = owner ?? new Subtree(subdirectory.FullName);
                            if (owner == null) totals.Add(first);
                            pending.Push((subdirectory.FullName, first));
                            continue;
                        }
                        var file = (FileInfo)entry;
                        var size = file.Length;
                        count++;
                        bytes += size;
                        if (owner != null) { owner.Count++; owner.Bytes += size; }
                        if (top.Count < 20 || size > top.Peek().Length)
                        {
                            top.Enqueue(new(file.FullName, size, file.LastWriteTime), size);
                            if (top.Count > 20) top.Dequeue();
                        }
                    }
                    catch (Exception ex) when (LocalFiles.Expected(ex)) { Skip(entry.FullName, LocalFiles.Reason(ex)); }
                }
                if (owner != null && !token.IsCancellationRequested) owner.Visited = true;
            }
            catch (Exception ex) when (LocalFiles.Expected(ex)) { Skip(work.Path, LocalFiles.Reason(ex)); }
            Notify();
        }
        var folders = totals.Where(f => f.Visited).Select(f => new FolderSize(f.Path, f.Bytes, f.Count))
            .OrderByDescending(f => f.Length).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var files = top.UnorderedItems.Select(x => x.Element).OrderByDescending(f => f.Length)
            .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(root, folders, files, count, new(denied, online, links, other), bytes, token.IsCancellationRequested, issues);
    }
}
