using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConfigSuppressionAnalyzer : DiagnosticAnalyzer
{
    internal const string AnalyzerConfigInput = "AnalyzerConfig";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [HouseDiagnostics.NoWarn, HouseDiagnostics.SeverityKey, HouseDiagnostics.GeneratedCodeKey];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var files = new ServiceFiles(start.Options, start.CancellationToken);
            start.RegisterAdditionalFileAction(file => AnalyzeFile(file, files));
        });
    }

    private static void AnalyzeFile(AdditionalFileAnalysisContext context, ServiceFiles files)
    {
        var file = context.AdditionalFile;
        var isAnalyzerConfig = ServiceFiles.InputOf(file, context.Options) is AnalyzerConfigInput;
        if ((!isAnalyzerConfig && !files.IsReadAsMSBuild(file, context.Options)) || file.GetText(context.CancellationToken) is not { } text)
        {
            return;
        }

        if (isAnalyzerConfig)
        {
            Report(context, text, HouseDiagnostics.SeverityKey, AnalyzerConfigKeys.Severities(text));
            Report(context, text, HouseDiagnostics.GeneratedCodeKey, AnalyzerConfigKeys.GeneratedCode(text));
            return;
        }

        Report(context, text, HouseDiagnostics.NoWarn, MSBuildNoWarn.Find(file.Path, text.ToString()));
    }

    private static void Report(
        AdditionalFileAnalysisContext context, SourceText text, DiagnosticDescriptor descriptor, IReadOnlyList<ConfigFinding> findings)
    {
        var file = context.AdditionalFile;
        foreach (var finding in findings)
        {
            var span = text.Lines[Math.Min(finding.LineIndex, text.Lines.Count - 1)].Span;
            var location = Location.Create(file.Path, span, text.Lines.GetLinePositionSpan(span));
            context.ReportDiagnostic(Diagnostic.Create(descriptor, location, finding.Subject));
        }
    }
}
