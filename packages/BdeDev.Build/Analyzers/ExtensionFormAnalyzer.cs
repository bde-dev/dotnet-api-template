using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ExtensionFormAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [HouseDiagnostics.ExtensionBlockForm];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeBlock, SyntaxKind.ExtensionBlockDeclaration);
    }

    private static void AnalyzeBlock(SyntaxNodeAnalysisContext context)
    {
        var block = (ExtensionBlockDeclarationSyntax)context.Node;
        if (!HouseScope.IsHandWritten(block.SyntaxTree, context.Options)
            || block.Members.Count == 0
            || !block.Members.All(IsInstanceMethod))
        {
            return;
        }

        var receiver = block.ParameterList?.Parameters.FirstOrDefault()?.Type?.ToString() ?? "T";
        context.ReportDiagnostic(Diagnostic.Create(HouseDiagnostics.ExtensionBlockForm, block.Keyword.GetLocation(), receiver));
    }

    private static bool IsInstanceMethod(MemberDeclarationSyntax member) =>
        member is MethodDeclarationSyntax method && !method.Modifiers.Any(SyntaxKind.StaticKeyword);
}
