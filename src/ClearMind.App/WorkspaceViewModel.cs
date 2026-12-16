using System.ComponentModel;
using System.Runtime.CompilerServices;
using ClearMind.Core;
#if EXECUTION
using ClearMind.Execution;
#endif

namespace ClearMind;

internal sealed class WorkspaceViewModel : INotifyPropertyChanged
{
    internal IFileSource Files { get; }
    internal IRecordStore Records { get; }
    private string heading = "", subtitle = "";
    public string Heading { get => heading; set => Set(ref heading, value); }
    public string Subtitle { get => subtitle; set => Set(ref subtitle, value); }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set(ref string field, string value, [CallerMemberName] string? name = null)
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new(name));
    }

    internal ScanResult? Scan { get; set; }
    internal readonly HashSet<Entry> Chosen = new(ReferenceEqualityComparer.Instance);
    internal Analysis? Analysis { get; set; }
    internal Inspection? Inspection { get; set; }
    internal Report? Report { get; set; }
    internal bool PreviewOnly { get; set; }
    internal bool IsDemo { get; }
    internal bool Reviewing { get; set; }
    internal bool CanReview => !PreviewOnly && !Reviewing && Chosen.Count != 0 && Scan != null;
    internal long SelectedBytes => Chosen.Sum(e => e.Metadata.Allocated);

#if EXECUTION
    private readonly Executor executor;
#endif

    internal static WorkspaceViewModel Create()
    {
#if DEMO
        var demo = new DemoSource();
        return new(demo, demo);
#else
        var context = new LocalContext();
        return new(new Cleaner(context), new Storage(context.Root));
#endif
    }

    internal WorkspaceViewModel(IFileSource files, IRecordStore records)
    {
        Files = files;
        Records = records;
#if EXECUTION
        executor = new((Cleaner)files);
#elif DEMO
        IsDemo = true;
#else
        PreviewOnly = true;
#endif
    }

    internal void ResetScan()
    {
        Files.Invalidate();
        Scan = null;
        Chosen.Clear();
    }

    internal Batch PrepareReview()
    {
        if (!CanReview) throw new InvalidOperationException();
#if EXECUTION
        var batch = executor.Freeze(Scan!, Chosen);
#else
        var batch = new Batch(Scan!, Chosen);
#endif
        Reviewing = true;
        return batch;
    }

    internal void EndReview(Batch batch)
    {
#if EXECUTION
        executor.Discard(batch);
#endif
        Reviewing = false;
    }

#if EXECUTION
    internal void AcknowledgeRisk(Batch batch)
    {
        if (PreviewOnly || !Reviewing || !ReferenceEquals(Scan, batch.Source) ||
            !Chosen.SetEquals(batch.Items)) throw new InvalidOperationException();
        executor.AcknowledgeRisk(batch);
    }

    internal void Confirm(Batch batch)
    {
        if (PreviewOnly || !Reviewing || !ReferenceEquals(Scan, batch.Source) ||
            !Chosen.SetEquals(batch.Items)) throw new InvalidOperationException();
        executor.Authorize(batch);
    }

    internal Report Execute(Batch batch, CancellationToken token, IProgress<ProgressInfo> progress) =>
        executor.Execute(batch, token, progress);
#endif
}
