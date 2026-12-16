namespace ClearMind.Core;

// The product has no directory parameter, environment switch or fixture constructor.
// Resolve the Windows known folder again immediately before a batch is executed.
internal sealed class LocalContext
{
    internal string Root { get; } = ResolveRoot();
    internal string ExecutionRoot() => ResolveRoot();
    internal TimeProvider Clock => TimeProvider.System;
    internal string[] Protections() => new Storage(Root).Load().ProtectedPaths;
    private static string ResolveRoot() => LocalFiles.Normalize(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify));
}
