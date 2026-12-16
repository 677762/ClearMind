namespace ClearMind.Core;

internal sealed class Batch(ScanResult scan, IReadOnlyList<Entry> items)
{
    internal readonly ScanResult Source = scan;
    internal readonly IReadOnlyList<Entry> Items = items;
}

internal sealed record Report(Summary Summary, long SelectedBytes, IReadOnlyList<string> Issues);

internal sealed partial class Cleaner
{
    private Batch? prepared;

    internal Batch Freeze(ScanResult source, IEnumerable<Entry> selection)
    {
        lock (gate)
        {
            if (!ReferenceEquals(source, current)) throw new InvalidOperationException();
            var selected = new HashSet<Entry>(selection, ReferenceEqualityComparer.Instance);
            var items = source.Items.Where(selected.Contains).ToArray();
            if (items.Length == 0 || items.Length != selected.Count ||
                items.Select(item => item.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != items.Length)
                throw new InvalidOperationException();
            return prepared = new Batch(source, Array.AsReadOnly(items));
        }
    }

    internal Report Execute(Batch batch, CancellationToken token, IProgress<ProgressInfo>? progress = null)
    {
        lock (gate)
        {
            if (!ReferenceEquals(prepared, batch) || !ReferenceEquals(current, batch.Source))
                throw new InvalidOperationException();
            current = null;
            prepared = null;
            generation++;
        }

        var issues = new List<string>();
        int success = 0, skipped = 0, failed = 0;
        long bytes = 0;
        var before = FreeBytes();
        foreach (var item in batch.Items)
        {
            if (token.IsCancellationRequested) break;
            try
            {
                var reason = ProcessOne(item, batch.Source.Started);
                if (reason == null) { success++; bytes += item.Metadata.Length; }
                else { skipped++; issues.Add($"跳过 · {reason}　{item.Path}"); }
            }
            catch (Exception ex) when (LocalFiles.Expected(ex) || ex is System.Text.Json.JsonException or InvalidDataException)
            {
                skipped++;
                issues.Add($"跳过 · {LocalFiles.Reason(ex)}　{item.Path}");
            }
            catch (DispositionException ex)
            {
                failed++;
                issues.Add($"失败 · {ex.Message}　{item.Path}");
            }
            progress?.Report(new(success + skipped + failed, skipped, bytes));
        }
        var after = FreeBytes();
        int pending = batch.Items.Count - success - skipped - failed;
        return new(new(clock.GetLocalNow(), Catalog.Version, batch.Items.Count, success, skipped, failed, pending, bytes, after - before),
                   batch.Items.Sum(e => e.Metadata.Length), issues.AsReadOnly());
    }

    private long? FreeBytes()
    {
        try { return new DriveInfo(Path.GetPathRoot(Root)!).AvailableFreeSpace; }
        catch (Exception ex) when (LocalFiles.Expected(ex)) { return null; }
    }

    private sealed class DispositionException(string message) : Exception(message);
}
