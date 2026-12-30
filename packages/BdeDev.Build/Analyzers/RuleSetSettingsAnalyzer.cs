using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RuleSetSettingsAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [HouseDiagnostics.WarningsAsErrorsOff, HouseDiagnostics.AnalyzersOff, HouseDiagnostics.AnalysisLevelLowered, HouseDiagnostics.NullableLowered, HouseDiagnostics.AdvisoryAuditTurnedDown];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var global = start.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            var latest = global.TryGetValue(RuleSetSettings.LatestAnalysisLevelKey, out var value) ? value : null;
            string Evaluated(string name) => global.TryGetValue("build_property." + name, out var setting) ? setting : "";
            var files = new ServiceFiles(start.Options, start.CancellationToken);
            var reportedInFiles = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            start.RegisterAdditionalFileAction(file => AnalyzeProjectFile(file, files, Evaluated, latest, reportedInFiles));
            start.RegisterCompilationEndAction(end => AnalyzeEvaluated(end, Evaluated, latest, reportedInFiles));
        });
    }

    private static void AnalyzeProjectFile(
        AdditionalFileAnalysisContext context,
        ServiceFiles files,
        Func<string, string> evaluated,
        string? latest,
        ConcurrentDictionary<string, bool> reportedInFiles)
    {
        var file = context.AdditionalFile;
        if (!files.IsReadAsMSBuild(file, context.Options) || file.GetText(context.CancellationToken) is not { } text)
        {
            return;
        }

        foreach (var finding in RuleSetSettings.FindInProjectFile(text.ToString(), evaluated, latest))
        {
            reportedInFiles.TryAdd(finding.Property, value: true);
            var span = text.Lines[Math.Min(finding.LineIndex, text.Lines.Count - 1)].Span;
            var location = Location.Create(file.Path, span, text.Lines.GetLinePositionSpan(span));
            context.ReportDiagnostic(Diagnostic.Create(finding.Descriptor, location, finding.Subject, finding.Remedy));
        }
    }

    private static void AnalyzeEvaluated(
        CompilationAnalysisContext context, Func<string, string> evaluated, string? latest, ConcurrentDictionary<string, bool> reportedInFiles)
    {
        if (!HouseScope.IsHouseBuild(context.Options))
        {
            return;
        }

        foreach (var finding in RuleSetSettings.FindEvaluated(evaluated, latest))
        {
            if (!reportedInFiles.ContainsKey(finding.Property))
            {
                context.ReportDiagnostic(Diagnostic.Create(finding.Descriptor, Location.None, finding.Subject, finding.Remedy));
            }
        }
    }
}
