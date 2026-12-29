using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CommentAnalyzer : DiagnosticAnalyzer
{
    private const string LineComment = "// comment";
    private const string BlockComment = "/* */ comment";
    private const string DocComment = "/// comment";
    private const string BlockDocComment = "/** */ comment";
    private const string PackageNote = "; /// stays only on externally visible API of a BdeDev package";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [HouseDiagnostics.Comment];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterSemanticModelAction(AnalyzeFile);
    }

    private static void AnalyzeFile(SemanticModelAnalysisContext context)
    {
        var model = context.SemanticModel;
        if (!HouseScope.IsHandWritten(model.SyntaxTree, context.Options))
        {
            return;
        }

        var keepsPublicDocs = HouseScope.IsBdeDevPackage(model.Compilation, context.Options);
        var note = keepsPublicDocs ? PackageNote : "";
        var root = model.SyntaxTree.GetRoot(context.CancellationToken);
        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: true))
        {
            var form = FormOf(trivia);
            if (form is null)
            {
                continue;
            }

            if (string.Equals(form, DocComment, StringComparison.Ordinal) && keepsPublicDocs && DocumentsVisibleApi(trivia, model, context.CancellationToken))
            {
                continue;
            }

            var location = Location.Create(model.SyntaxTree, trivia.FullSpan);
            context.ReportDiagnostic(Diagnostic.Create(HouseDiagnostics.Comment, location, form, note));
        }
    }

    private static string? FormOf(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) ? (IsDocText(trivia.ToString()) ? DocComment : LineComment)
        : trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) ? DocComment
        : trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) ? BlockComment
        : trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia) ? BlockDocComment
        : null;

    private static bool IsDocText(string text) =>
        text.StartsWith("///", StringComparison.Ordinal) && !text.StartsWith("////", StringComparison.Ordinal);

    private static bool DocumentsVisibleApi(SyntaxTrivia trivia, SemanticModel model, CancellationToken cancellationToken)
    {
        var token = trivia.Token;
        var declaration = token.Parent?.FirstAncestorOrSelf<MemberDeclarationSyntax>();
        if (declaration is null || declaration.GetFirstToken() != token)
        {
            return false;
        }

        var symbol = declaration is BaseFieldDeclarationSyntax field
            ? field.Declaration.Variables.Select(variable => model.GetDeclaredSymbol(variable, cancellationToken)).FirstOrDefault()
            : model.GetDeclaredSymbol(declaration, cancellationToken);

        return symbol is not null and not INamespaceSymbol && HouseScope.IsExternallyVisible(symbol);
    }
}
