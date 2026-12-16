namespace ClearMind.Core;

// A review is an immutable subset of one scan. Possession alone does not authorize execution.
internal sealed class Batch
{
    internal ScanResult Source { get; }
    internal IReadOnlyList<Entry> Items { get; }
    internal bool NeedsRiskReview => Items.Any(e => e.Rule.Level == Risk.Caution);
    internal Batch(ScanResult scan, IEnumerable<Entry> selection)
    {
        var selected = new HashSet<Entry>(selection, ReferenceEqualityComparer.Instance);
        var items = scan.Items.Where(selected.Contains).ToArray();
        if (items.Any(e => !e.Verdict.Eligible || e.Rule.Level == Risk.Blocked ||
                           scan.IsTemp != (e.Rule.Level is Risk.Manual or Risk.Caution)) ||
            items.Length == 0 || items.Length != selected.Count ||
            items.Select(item => item.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != items.Length)
            throw new InvalidOperationException();
        Source = scan;
        Items = Array.AsReadOnly(items);
    }
}

internal sealed record Report(Summary Summary, long SelectedBytes, int Retained, IReadOnlyList<string> Issues);
