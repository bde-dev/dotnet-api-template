using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class HouseBuildAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [HouseDiagnostics.HouseBuildMissing];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(compilation =>
        {
            if (!HouseScope.IsHouseBuild(compilation.Options))
            {
                compilation.ReportDiagnostic(Diagnostic.Create(HouseDiagnostics.HouseBuildMissing, Location.None));
            }
        });
    }
}
