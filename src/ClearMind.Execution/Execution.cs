using ClearMind.Core;

namespace ClearMind.Execution;

internal sealed partial class Executor(Cleaner scanner)
{
    private readonly object gate = new();
    private Batch? prepared, riskReviewed, authorized;

    internal Batch Freeze(ScanResult source, IEnumerable<Entry> selection)
    {
        lock (gate)
        {
            scanner.RequireCurrent(source);
            if (authorized != null) throw new InvalidOperationException();
            riskReviewed = null;
            return prepared = new Batch(source, selection);
        }
    }

    internal void Discard(Batch batch)
    {
        lock (gate)
        {
            if (ReferenceEquals(prepared, batch)) prepared = null;
            if (ReferenceEquals(riskReviewed, batch)) riskReviewed = null;
            if (ReferenceEquals(authorized, batch)) authorized = null;
        }
    }

    internal void AcknowledgeRisk(Batch batch)
    {
        lock (gate)
        {
            if (!ReferenceEquals(prepared, batch) || !batch.NeedsRiskReview || riskReviewed != null)
                throw new InvalidOperationException();
            scanner.RequireCurrent(batch.Source);
            riskReviewed = batch;
        }
    }

    internal void Authorize(Batch batch)
    {
        lock (gate)
        {
            if (prepared == null || !ReferenceEquals(prepared, batch)) throw new InvalidOperationException();
            scanner.RequireCurrent(batch.Source);
            if (batch.NeedsRiskReview && !ReferenceEquals(riskReviewed, batch)) throw new InvalidOperationException();
            riskReviewed = prepared = null;
            authorized = batch;
        }
    }

    internal Report Execute(Batch batch, CancellationToken token, IProgress<ProgressInfo>? progress = null)
    {
        lock (gate)
        {
            if (authorized == null || !ReferenceEquals(authorized, batch)) throw new InvalidOperationException();
            authorized = null;
            scanner.RequireCurrent(batch.Source, consume: true);
        }

        var context = scanner.Context;
        var root = context.ExecutionRoot();
        if (!string.Equals(scanner.Root, root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
        var issues = new List<string>();
        int success = 0, skipped = 0, failed = 0;
        long bytes = 0;
        var before = FreeBytes(root);
        foreach (var item in batch.Items)
        {
            if (token.IsCancellationRequested) break;
            try
            {
                var reason = ProcessOne(root, context, item, batch.Source);
                if (reason == null) { success++; bytes += item.Metadata.Allocated; }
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
        var after = FreeBytes(root);
        int pending = batch.Items.Count - success - skipped - failed;
        return new(new(context.Clock.GetLocalNow(), Catalog.Version, batch.Items.Count, success, skipped, failed,
                       pending, bytes, after - before), batch.Items.Sum(e => e.Metadata.Allocated),
                   batch.Source.Items.Count - batch.Items.Count, issues.AsReadOnly());
    }

    private static long? FreeBytes(string root)
    {
        try { return new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace; }
        catch (Exception ex) when (LocalFiles.Expected(ex)) { return null; }
    }

    private sealed class DispositionException(string message) : Exception(message);
}
