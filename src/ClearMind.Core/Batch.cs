namespace ClearMind.Core;

// A review is an immutable subset of one scan. Possession alone does not authorize execution.
internal sealed class Batch
{
    internal ScanResult Source { get; }
    internal IReadOnlyList<Entry> Items { get; }
    internal Batch(ScanResult scan, IEnumerable<Entry> selection)
    {
        var selected = new HashSet<Entry>(selection, ReferenceEqualityComparer.Instance);
        var items = scan.Items.Where(selected.Contains).ToArray();
        if (items.Length == 0 || items.Length != selected.Count ||
            items.Select(item => item.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != items.Length)
            throw new InvalidOperationException();
        Source = scan;
        Items = Array.AsReadOnly(items);
    }
}

internal sealed record Report(Summary Summary, long SelectedBytes, int Retained, IReadOnlyList<string> Issues);
