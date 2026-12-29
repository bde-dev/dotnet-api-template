using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OwnNamespaceAnalyzer : DiagnosticAnalyzer
{
    private const string GlobalUsingsFile = "GlobalUsings.cs";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [HouseDiagnostics.OwnNamespaceUsing];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var own = new OwnNamespaces(HouseScope.OwnAssemblies(start.Compilation, start.Options));
            start.RegisterSyntaxNodeAction(node => AnalyzeUsing(node, own), SyntaxKind.UsingDirective);
        });
    }

    private static void AnalyzeUsing(SyntaxNodeAnalysisContext context, OwnNamespaces own)
    {
        var directive = (UsingDirectiveSyntax)context.Node;
        var tree = directive.SyntaxTree;
        if (IsGlobalUsingsFile(tree.FilePath) || !HouseScope.IsHandWritten(tree, context.Options))
        {
            return;
        }

        var symbol = context.SemanticModel.GetSymbolInfo(directive.NamespaceOrType, context.CancellationToken).Symbol;
        var isOwn = symbol switch
        {
            INamespaceSymbol ns => own.Contains(ns),
            ITypeSymbol type => own.Declares(type),
            _ => false,
        };

        if (isOwn)
        {
            context.ReportDiagnostic(Diagnostic.Create(HouseDiagnostics.OwnNamespaceUsing, directive.GetLocation(), Imported(directive)));
        }
    }

    private static string Imported(UsingDirectiveSyntax directive)
    {
        var modifier = directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) ? "static " : "";
        var alias = directive.Alias is { } nameEquals ? $"{nameEquals.Name.Identifier.ValueText} = " : "";
        return $"{modifier}{alias}{directive.NamespaceOrType}";
    }

    private static bool IsGlobalUsingsFile(string path)
    {
        var start = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\')) + 1;
        return string.Equals(path.Substring(start), GlobalUsingsFile, StringComparison.Ordinal);
    }

    private sealed class OwnNamespaces(ImmutableHashSet<IAssemblySymbol> assemblies)
    {
        private readonly ConcurrentDictionary<INamespaceSymbol, bool> _verdicts = new(SymbolEqualityComparer.Default);

        public bool Declares(ITypeSymbol type) => type.ContainingAssembly is { } assembly && assemblies.Contains(assembly);

        public bool Contains(INamespaceSymbol ns) => _verdicts.GetOrAdd(ns, Decide);

        private bool Decide(INamespaceSymbol ns)
        {
            if (ns.IsGlobalNamespace)
            {
                return false;
            }

            var holdsOwnTypes = false;
            foreach (var part in ns.ConstituentNamespaces)
            {
                if (!HoldsTypes(part))
                {
                    continue;
                }

                if (part.ContainingAssembly is not { } assembly || !assemblies.Contains(assembly))
                {
                    return false;
                }

                holdsOwnTypes = true;
            }

            return holdsOwnTypes;
        }

        private static bool HoldsTypes(INamespaceSymbol ns) =>
            !ns.GetTypeMembers().IsEmpty || ns.GetNamespaceMembers().Any(HoldsTypes);
    }
}
