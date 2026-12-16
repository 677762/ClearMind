using ClearMind.Core;
using System.ComponentModel;

namespace ClearMind.Tests;

internal static partial class Program
{
    private static void ExtraChecks(string[] args)
    {
        if (args.Contains("--require-symlinks"))
        {
            Test("real file and directory symlinks", () =>
            {
                var s=new Samples();
                var target=s.Add(@"other\original.tmp",45);
                var hash=Samples.Hash(target);
                Directory.CreateDirectory(s.Temp);
                var alias=Path.Combine(s.Temp,"link.tmp");
                File.CreateSymbolicLink(alias,target);
                Directory.CreateSymbolicLink(s.Dumps,Path.GetDirectoryName(target)!);
                var result=s.Engine.Scan();
                Check(result.Items.Count==0 && result.Issues.Count>0);
                Check(!s.Engine.Inspect(alias).Verdict.Eligible && Analyzer.Walk(s.Temp,default).Count==0);
                Check(Samples.Hash(target)==hash);
            });
        }

        Test("simulated access denied when revalidating", () =>
        {
            var s=new Samples();
            var file = s.Add(@"Temp\protected.tmp");
            var deny=false;
            var cleaner=new Cleaner(s.Root,()=>deny ? throw new UnauthorizedAccessException() : [],new FixedClock());
            var scan=cleaner.Scan();
            var batch=cleaner.Freeze(scan,scan.Items);
            deny=true;
            var report=cleaner.Execute(batch,default);
            Check(report.Summary.Skipped==1 && report.Summary.Deleted==0 && File.Exists(file));
            Check(report.Issues.Single().Contains("权限"));
        });

        Test("hidden, read-only, offline and remote paths", () =>
        {
            var s=new Samples();
            var p=s.Add(@"Temp\hidden.tmp");
            var q=s.Add(@"Temp\readOnly.tmp");
            File.SetAttributes(p,FileAttributes.Hidden);
            File.SetAttributes(q,FileAttributes.ReadOnly);
            Check(s.Engine.Scan().Items.Count==0);
            File.SetAttributes(q,FileAttributes.Normal);
            var entry=s.Engine.Scan().Items.Single();
            Check(!Catalog.Explain(s.Root,q,entry.Metadata with {Attributes=FileAttributes.Offline},
                FixedClock.Now.UtcDateTime,[]).Eligible);
            Check(!LocalFiles.IsLocal(@"\\server\share\file.tmp") && !LocalFiles.IsLocal(@"C:\bad.tmp:ads"));
            Check(!LocalFiles.IsLocal(@"\\?\GLOBALROOT") && !LocalFiles.IsLocal(@"C:\bad.\file.tmp"));
        });

        Test("pre-cancelled scan invalidates old batch", () =>
        {
            var s=new Samples();
            var p=s.Add(@"Temp\old.tmp");
            var scan=s.Engine.Scan();
            var batch=s.Engine.Freeze(scan,scan.Items);
            try { s.Engine.Scan(new CancellationToken(true)); throw new Exception("ignored cancellation"); }
            catch (OperationCanceledException) { }
            Rejected(()=>s.Engine.Execute(batch,default));
            Check(File.Exists(p));
        });
    }
}
