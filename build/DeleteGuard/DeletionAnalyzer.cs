using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ClearMind.Build;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DeletionAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Ban = new(
        "CM0001", "Deletion is restricted to ClearMind.Execution",
        "'{0}' may only be used by ClearMind.Execution", "Safety",
        DiagnosticSeverity.Error, isEnabledByDefault: true,
        customTags: [WellKnownDiagnosticTags.NotConfigurable]);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Ban];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterOperationAction(c =>
        {
            ISymbol? symbol = c.Operation switch
            {
                IInvocationOperation i => i.TargetMethod,
                IMethodReferenceOperation m => m.Method,
                IFieldReferenceOperation f => f.Field,
                _ => null
            };
            if (symbol != null && Blocked(symbol))
                c.ReportDiagnostic(Diagnostic.Create(Ban, c.Operation.Syntax.GetLocation(), symbol.ToDisplayString()));
        }, OperationKind.Invocation, OperationKind.MethodReference, OperationKind.FieldReference);
        context.RegisterSymbolAction(c =>
        {
            if (c.Symbol is not IMethodSymbol method || method.GetDllImportData() is not { } import) return;
            var name = import.EntryPointName ?? method.Name;
            if (name is "DeleteFile" or "DeleteFileW" or "DeleteFileA" or "RemoveDirectory" or
                "RemoveDirectoryW" or "RemoveDirectoryA" or "SetFileInformationByHandle" or
                "NtSetInformationFile" or "NtDeleteFile" or "SHFileOperation" or "SHFileOperationA" or "SHFileOperationW")
                c.ReportDiagnostic(Diagnostic.Create(Ban, method.Locations[0], name));
        }, SymbolKind.Method);
    }

    private static bool Blocked(ISymbol symbol) => symbol.ContainingType?.ToDisplayString() switch
    {
        "System.IO.File" or "System.IO.FileInfo" or "System.IO.Directory" or
        "System.IO.DirectoryInfo" or "System.IO.FileSystemInfo" => symbol.Name == "Delete",
        "System.IO.FileOptions" => symbol.Name == "DeleteOnClose",
        "Microsoft.VisualBasic.FileIO.FileSystem" or "Microsoft.VisualBasic.MyServices.FileSystemProxy" =>
            symbol.Name is "DeleteFile" or "DeleteDirectory",
        _ => false
    };
}
