namespace ClearMind.Core;

internal sealed record LargeFile(string Path, long Length, DateTime Modified);
internal sealed record Analysis(string Folder, IReadOnlyList<LargeFile> Top, int Count, int Skipped,
    long Bytes, bool Stopped, IReadOnlyList<string> Issues);

internal static class Analyzer
{
    internal static Analysis Walk(string input, CancellationToken token, IProgress<ProgressInfo>? progress = null)
    {
        var root = LocalFiles.Normalize(input);
        var pending = new Stack<string>();
        var top = new PriorityQueue<LargeFile, long>();
        var issues = new List<string>();
        int count = 0, skipped = 0;
        long bytes = 0, lastUpdate = 0;
        void Skip(string path, string reason)
        {
            skipped++;
            if (issues.Count < 30) issues.Add($"{reason}  ·  {path}");
        }
        pending.Push(root);
        while (pending.TryPop(out var folder) && !token.IsCancellationRequested)
        {
            try
            {
                using var guard = new LocalFiles.DirectoryGuard(folder);
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                {
                    if (token.IsCancellationRequested) break;
                    if (Environment.TickCount64 - lastUpdate > 100)
                    {
                        progress?.Report(new(count, skipped, bytes));
                        lastUpdate = Environment.TickCount64;
                    }
                    try
                    {
                        if ((entry.Attributes & (LocalFiles.Indirect | FileAttributes.Device)) != 0)
                        {
                            Skip(entry.FullName, "链接或云占位");
                            continue;
                        }
                        if (entry is DirectoryInfo subdirectory) { pending.Push(subdirectory.FullName); continue; }
                        var file = (FileInfo)entry;
                        var size = file.Length;
                        count++;
                        bytes += size;
                        if (top.Count < 20 || size > top.Peek().Length)
                        {
                            top.Enqueue(new(file.FullName, size, file.LastWriteTime), size);
                            if (top.Count > 20) top.Dequeue();
                        }
                    }
                    catch (Exception ex) when (LocalFiles.Expected(ex)) { Skip(entry.FullName, LocalFiles.Reason(ex)); }
                }
            }
            catch (Exception ex) when (LocalFiles.Expected(ex)) { Skip(folder, LocalFiles.Reason(ex)); }
        }
        return new(root, top.UnorderedItems.Select(x => x.Element).OrderByDescending(f => f.Length)
            .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray(), count, skipped, bytes,
            token.IsCancellationRequested, issues);
    }
}
