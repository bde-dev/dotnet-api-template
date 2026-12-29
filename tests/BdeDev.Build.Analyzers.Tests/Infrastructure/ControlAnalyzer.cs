using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers.Tests.Infrastructure;

internal static class ControlAnalyzer
{
    public const string Id = "TST0001";

    private const string Source = """
        using System.Collections.Immutable;
        using Microsoft.CodeAnalysis;
        using Microsoft.CodeAnalysis.CSharp;
        using Microsoft.CodeAnalysis.Diagnostics;
        using Microsoft.CodeAnalysis.Text;

        [DiagnosticAnalyzer(LanguageNames.CSharp)]
        public sealed class Control : DiagnosticAnalyzer
        {
            private static readonly DiagnosticDescriptor Rule = new(
                "TST0001", "Control", "Configurable control diagnostic", "Control", DiagnosticSeverity.Warning, isEnabledByDefault: true);

            public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

            public override void Initialize(AnalysisContext context)
            {
                context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
                context.EnableConcurrentExecution();
                context.RegisterSyntaxTreeAction(tree =>
                {
                    foreach (var trivia in tree.Tree.GetRoot(tree.CancellationToken).DescendantTrivia(descendIntoTrivia: true))
                    {
                        if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
                        {
                            tree.ReportDiagnostic(Diagnostic.Create(Rule, trivia.GetLocation()));
                        }
                    }
                });
                context.RegisterCompilationAction(compilation => compilation.ReportDiagnostic(Diagnostic.Create(Rule, Location.None)));
                context.RegisterAdditionalFileAction(file => file.ReportDiagnostic(
                    Diagnostic.Create(Rule, Location.Create(file.AdditionalFile.Path, new TextSpan(0, 0), new LinePositionSpan()))));
            }
        }
        """;

    private static readonly Lazy<Type> _type = new(Compile);

    public static DiagnosticAnalyzer Create() =>
        Activator.CreateInstance(_type.Value) as DiagnosticAnalyzer
        ?? throw new InvalidOperationException("The control analyser did not instantiate.");

    private static Type Compile()
    {
        MetadataReference[] roslyn =
        [
            MetadataReference.CreateFromFile(typeof(DiagnosticAnalyzer).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(CSharpSyntaxTree).Assembly.Location),
        ];
        var compilation = CSharpCompilation.Create(
            "Control",
            [CSharpSyntaxTree.ParseText(Source)],
            [.. FrameworkReferences.All, .. roslyn],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        return result.Success
            ? Assembly.Load(image.ToArray()).GetType("Control", throwOnError: true)
                ?? throw new InvalidOperationException("The control analyser type is missing.")
            : throw new InvalidOperationException(
                $"The control analyser does not compile: {string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.ToString()))}");
    }
}
