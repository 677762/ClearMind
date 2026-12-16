using ClearMind.Core;
using ClearMind.Tests;

namespace ClearMind.Core
{
    internal sealed class LocalContext
    {
        private readonly Func<string[]> protections;
        internal string Root { get; }
        internal TimeProvider Clock { get; }

        internal LocalContext() : this(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) { }

        internal LocalContext(string root, Func<string[]>? protections = null, TimeProvider? clock = null)
        {
            Root = LocalFiles.Normalize(root);
            this.protections = protections ?? (() => new Storage(Root).Load().ProtectedPaths);
            Clock = clock ?? TimeProvider.System;
        }

        internal string ExecutionRoot()
        {
            if (!Root.StartsWith(Program.Artifacts + "\\", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Test execution outside the fixture tree is prohibited.");
            return Root;
        }

        internal string[] Protections() => protections();
    }
}

namespace ClearMind
{
    public partial class MainWindow
    {
        internal MainWindow(string root) : this(new WorkspaceViewModel(new Cleaner(new LocalContext(root)), new Storage(root))) { }
    }
}

namespace ClearMind.Tests
{
    // Tests that intend to approve a review must explicitly call ConfirmAndRun.
    internal sealed class FixtureSession(string root, Func<string[]> protections, TimeProvider clock)
    {
        private readonly Cleaner scanner = new(new LocalContext(root, protections, clock));
        private Executor? executor;
        internal Executor Execution => executor ??= new(scanner);
        internal ScanResult Scan(CancellationToken token = default) => scanner.Scan(token);
        internal Inspection Inspect(string path) => scanner.Inspect(path);
        internal Batch Freeze(ScanResult scan, IEnumerable<Entry> chosen) => Execution.Freeze(scan, chosen);
        internal void Discard(Batch batch) => Execution.Discard(batch);
        internal Report ConfirmAndRun(Batch batch, CancellationToken token, IProgress<ProgressInfo>? progress = null)
        {
            Execution.Authorize(batch);
            return Execution.Execute(batch, token, progress);
        }
    }
}
