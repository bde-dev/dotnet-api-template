using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConfigSuppressionAnalyzer : DiagnosticAnalyzer
{
    internal const string MSBuildInput = "MSBuild";
    internal const string AnalyzerConfigInput = "AnalyzerConfig";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [HouseDiagnostics.NoWarn, HouseDiagnostics.SeverityKey, HouseDiagnostics.GeneratedCodeKey];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterAdditionalFileAction(AnalyzeFile);
    }

    private static void AnalyzeFile(AdditionalFileAnalysisContext context)
    {
        var file = context.AdditionalFile;
        if (!context.Options.AnalyzerConfigOptionsProvider.GetOptions(file).TryGetValue(HouseScope.HouseInputKey, out var input))
        {
            return;
        }

        var text = file.GetText(context.CancellationToken);
        if (text is null)
        {
            return;
        }

        switch (input.Trim())
        {
            case MSBuildInput:
                Report(context, text, HouseDiagnostics.NoWarn, MSBuildNoWarn.Find(file.Path, text.ToString()));
                break;
            case AnalyzerConfigInput:
                Report(context, text, HouseDiagnostics.SeverityKey, AnalyzerConfigKeys.Severities(text));
                Report(context, text, HouseDiagnostics.GeneratedCodeKey, AnalyzerConfigKeys.GeneratedCode(text));
                break;
            default:
                break;
        }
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
