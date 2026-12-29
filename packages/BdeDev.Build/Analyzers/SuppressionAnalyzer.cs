using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SuppressionAnalyzer : DiagnosticAnalyzer
{
    private static readonly ImmutableHashSet<string> _suppressionAttributes = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "System.Diagnostics.CodeAnalysis.SuppressMessageAttribute",
        "System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [HouseDiagnostics.PragmaSuppression, HouseDiagnostics.AttributeSuppression, HouseDiagnostics.NullableDirective];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(AnalyzePragmas);
        context.RegisterSyntaxNodeAction(AnalyzeAttribute, SyntaxKind.Attribute);
    }

    private static void AnalyzePragmas(SyntaxTreeAnalysisContext context)
    {
        if (!HouseScope.IsHandWritten(context.Tree, context.Options))
        {
            return;
        }

        var root = context.Tree.GetRoot(context.CancellationToken);
        foreach (var directive in root.DescendantNodes(descendIntoTrivia: true).OfType<DirectiveTriviaSyntax>())
        {
            if (directive is PragmaWarningDirectiveTriviaSyntax pragma && pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword))
            {
                context.ReportDiagnostic(Diagnostic.Create(HouseDiagnostics.PragmaSuppression, pragma.GetLocation()));
            }

            if (directive is NullableDirectiveTriviaSyntax nullable && nullable.SettingToken.IsKind(SyntaxKind.DisableKeyword))
            {
                var setting = nullable.TargetToken.IsMissing || nullable.TargetToken.Span.IsEmpty
                    ? "disable"
                    : $"disable {nullable.TargetToken.ValueText}";
                context.ReportDiagnostic(Diagnostic.Create(HouseDiagnostics.NullableDirective, nullable.GetLocation(), setting));
            }
        }
    }

    private static void AnalyzeAttribute(SyntaxNodeAnalysisContext context)
    {
        var attribute = (AttributeSyntax)context.Node;
        if (!HouseScope.IsHandWritten(attribute.SyntaxTree, context.Options))
        {
            return;
        }

        var info = context.SemanticModel.GetSymbolInfo(attribute, context.CancellationToken);
        var type = (info.Symbol ?? info.CandidateSymbols.FirstOrDefault())?.ContainingType;
        if (type is null || !_suppressionAttributes.Contains(type.ToDisplayString()))
        {
            return;
        }

        var name = type.Name.Substring(0, type.Name.Length - "Attribute".Length);
        context.ReportDiagnostic(Diagnostic.Create(HouseDiagnostics.AttributeSuppression, attribute.GetLocation(), name));
    }
}
