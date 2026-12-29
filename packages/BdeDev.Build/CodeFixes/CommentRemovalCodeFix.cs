using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

namespace BdeDev.Build.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(CommentRemovalCodeFix))]
public sealed class CommentRemovalCodeFix : CodeFixProvider
{
    public const string CommentRuleId = "BDE0001";

    private const string Title = "Remove the comment";

    public override ImmutableArray<string> FixableDiagnosticIds { get; } = [CommentRuleId];

    public override FixAllProvider GetFixAllProvider() =>
        FixAllProvider.Create(async (context, document, diagnostics) =>
            await StripAsync(document, diagnostics, context.CancellationToken).ConfigureAwait(false));

    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            context.RegisterCodeFix(
                CodeAction.Create(Title, cancellation => StripAsync(context.Document, [diagnostic], cancellation), Title),
                diagnostic);
        }

        return Task.CompletedTask;
    }

    private static async Task<Document> StripAsync(Document document, ImmutableArray<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        return document.WithText(CommentStripper.Strip(text, diagnostics.Select(diagnostic => diagnostic.Location.SourceSpan)));
    }
}
