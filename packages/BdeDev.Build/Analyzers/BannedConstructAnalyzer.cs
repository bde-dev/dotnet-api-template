using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BannedConstructAnalyzer : DiagnosticAnalyzer
{
    private readonly ImmutableArray<BannedConstruct> _list;

    public BannedConstructAnalyzer()
        : this(BannedConstructList.All)
    {
    }

    internal BannedConstructAnalyzer(ImmutableArray<BannedConstruct> list)
    {
        _list = list;
    }

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [HouseDiagnostics.BannedPackage, HouseDiagnostics.BannedConstruct];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var isTest = HouseScope.IsTestProject(start.Compilation);
            var isBdeDevPackage = HouseScope.IsBdeDevPackage(start.Compilation, start.Options);
            var applicable = _list.Where(entry => entry.AppliesTo(isTest, isBdeDevPackage)).ToImmutableArray();
            var members = applicable.Where(entry => entry.Kind == BannedKind.Member).ToImmutableArray();
            var types = applicable.Where(entry => entry.Kind is BannedKind.DeclaredTypeSuffix or BannedKind.GenericType).ToImmutableArray();
            var genericTypes = applicable.Where(entry => entry.Kind == BannedKind.GenericType).ToImmutableArray();
            var packages = applicable.Where(entry => entry.Kind == BannedKind.Package).ToImmutableArray();

            if (!members.IsEmpty)
            {
                start.RegisterOperationAction(
                    operation => AnalyzeMemberUse(operation, members),
                    OperationKind.Invocation, OperationKind.PropertyReference, OperationKind.MethodReference);
            }

            if (!types.IsEmpty)
            {
                start.RegisterSymbolAction(symbol => AnalyzeDeclaredType(symbol, types), SymbolKind.NamedType);
            }

            if (!genericTypes.IsEmpty)
            {
                start.RegisterSyntaxNodeAction(node => AnalyzeGenericName(node, genericTypes), SyntaxKind.GenericName);
            }

            if (!packages.IsEmpty)
            {
                start.RegisterCompilationEndAction(end => AnalyzePackages(end, packages));
            }
        });
    }

    private static void AnalyzeMemberUse(OperationAnalysisContext context, ImmutableArray<BannedConstruct> members)
    {
        ISymbol? member = context.Operation switch
        {
            IInvocationOperation invocation => invocation.TargetMethod,
            IPropertyReferenceOperation property => property.Property,
            IMethodReferenceOperation method => method.Method,
            _ => null,
        };

        if (member is null || !HouseScope.IsHandWritten(context.Operation.Syntax.SyntaxTree, context.Options))
        {
            return;
        }

        var names = NamesOf(member).ToImmutableHashSet(StringComparer.Ordinal);
        foreach (var entry in members)
        {
            if (names.Contains(entry.Target))
            {
                var found = $"{entry.Label} ({member.ContainingType.Name}.{member.Name})";
                context.ReportDiagnostic(Diagnostic.Create(
                    HouseDiagnostics.BannedConstruct, context.Operation.Syntax.GetLocation(), found, entry.Because, entry.Instead));
            }
        }
    }

    private static IEnumerable<string> NamesOf(ISymbol member)
    {
        for (var current = member; current is not null; current = Overridden(current))
        {
            yield return $"{current.ContainingType.OriginalDefinition.ToDisplayString()}.{current.Name}";
        }
    }

    private static ISymbol? Overridden(ISymbol member) => member switch
    {
        IMethodSymbol method => method.OverriddenMethod,
        IPropertySymbol property => property.OverriddenProperty,
        _ => null,
    };

    private static void AnalyzeDeclaredType(SymbolAnalysisContext context, ImmutableArray<BannedConstruct> types)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        var location = type.Locations.FirstOrDefault(candidate =>
            candidate.IsInSource && HouseScope.IsHandWritten(candidate.SourceTree, context.Options));
        if (location is null)
        {
            return;
        }

        foreach (var entry in types)
        {
            var matches = entry.Kind == BannedKind.DeclaredTypeSuffix
                ? type.Name.EndsWith(entry.Target, StringComparison.Ordinal)
                : IsGenericNamed(type, entry.Target);
            if (matches)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    HouseDiagnostics.BannedConstruct, location, $"{entry.Label} ({type.Name})", entry.Because, entry.Instead));
            }
        }
    }

    private static void AnalyzeGenericName(SyntaxNodeAnalysisContext context, ImmutableArray<BannedConstruct> genericTypes)
    {
        if (!HouseScope.IsHandWritten(context.Node.SyntaxTree, context.Options)
            || context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken).Symbol is not INamedTypeSymbol type
            || SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, context.Compilation.Assembly))
        {
            return;
        }

        foreach (var entry in genericTypes)
        {
            if (IsGenericNamed(type, entry.Target))
            {
                var found = $"{entry.Label} ({type.ContainingNamespace.ToDisplayString()}.{type.Name})";
                context.ReportDiagnostic(Diagnostic.Create(
                    HouseDiagnostics.BannedConstruct, context.Node.GetLocation(), found, entry.Because, entry.Instead));
            }
        }
    }

    private static bool IsGenericNamed(INamedTypeSymbol type, string name) =>
        type.Arity > 0 && string.Equals(type.Name, name, StringComparison.Ordinal);

    private static void AnalyzePackages(CompilationAnalysisContext context, ImmutableArray<BannedConstruct> packages)
    {
        foreach (var identity in context.Compilation.ReferencedAssemblyNames)
        {
            foreach (var entry in packages)
            {
                if (string.Equals(identity.Name, entry.Target, StringComparison.Ordinal) || identity.Name.StartsWith(entry.Target + ".", StringComparison.Ordinal))
                {
                    var found = string.Equals(identity.Name, entry.Target, StringComparison.Ordinal) ? entry.Label : $"{entry.Label} ({identity.Name})";
                    context.ReportDiagnostic(Diagnostic.Create(
                        HouseDiagnostics.BannedPackage, Location.None, found, entry.Because, entry.Instead));
                }
            }
        }
    }
}
