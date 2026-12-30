using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RegistrationAnalyzer : DiagnosticAnalyzer
{
    private const string EndpointContract = "IEndpoint";
    private const string RouteTable = "EndpointExtensions";
    private const string HandlerRegistration = "Messaging";
    private const string Wolverine = "Wolverine";
    private const string MessagingPackage = "BdeDev.Messaging";
    private const string MessagingRoutes = "MessagingRoutes";
    private const string HandlerDeclaration = "Handler";

    private static readonly ImmutableHashSet<string> _handlerMethods = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "Handle", "Handles", "HandleAsync", "HandlesAsync", "Consume", "Consumes", "ConsumeAsync", "ConsumesAsync");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [HouseDiagnostics.UnroutedEndpoint, HouseDiagnostics.UnregisteredHandler];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
    }

    private static void Start(CompilationStartAnalysisContext start)
    {
        var compilation = start.Compilation;
        var contracts = compilation.GetSymbolsWithName(EndpointContract, SymbolFilter.Type, start.CancellationToken)
            .OfType<INamedTypeSymbol>()
            .Where(type => type.TypeKind == TypeKind.Interface)
            .ToImmutableHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var checksHandlers = !HouseScope.IsTestProject(compilation)
            && compilation.ReferencedAssemblyNames.Any(identity => string.Equals(identity.Name, Wolverine, StringComparison.Ordinal));
        if (contracts.IsEmpty && !checksHandlers)
        {
            return;
        }

        var endpoints = new ConcurrentBag<INamedTypeSymbol>();
        var handlers = new ConcurrentBag<INamedTypeSymbol>();
        var routed = new ConcurrentDictionary<ISymbol, bool>(SymbolEqualityComparer.Default);
        var registered = new ConcurrentDictionary<ISymbol, bool>(SymbolEqualityComparer.Default);

        start.RegisterSymbolAction(
            symbol =>
            {
                var type = (INamedTypeSymbol)symbol.Symbol;
                if (!contracts.IsEmpty && IsEndpoint(type, contracts))
                {
                    endpoints.Add(type);
                }

                if (checksHandlers && IsHandler(type))
                {
                    handlers.Add(type);
                }
            },
            SymbolKind.NamedType);

        start.RegisterSyntaxNodeAction(node => CollectRegistrations(node, routed, registered), SyntaxKind.ClassDeclaration);
        if (checksHandlers)
        {
            start.RegisterSyntaxNodeAction(node => CollectDeclaredHandlers(node, registered), SyntaxKind.InvocationExpression);
        }

        start.RegisterCompilationEndAction(end =>
        {
            Report(end, endpoints, routed, HouseDiagnostics.UnroutedEndpoint);
            Report(end, handlers, registered, HouseDiagnostics.UnregisteredHandler);
        });
    }

    private static void CollectRegistrations(
        SyntaxNodeAnalysisContext context, ConcurrentDictionary<ISymbol, bool> routed, ConcurrentDictionary<ISymbol, bool> registered)
    {
        var declaration = (ClassDeclarationSyntax)context.Node;
        var table = declaration.Identifier.ValueText switch
        {
            RouteTable => routed,
            HandlerRegistration => registered,
            _ => null,
        };

        if (table is null)
        {
            return;
        }

        foreach (var type in declaration.DescendantNodes().OfType<ExpressionSyntax>().SelectMany(expression => TypesPutToUse(expression, context)))
        {
            table.TryAdd(type.OriginalDefinition, value: true);
        }
    }

    private static IEnumerable<INamedTypeSymbol> TypesPutToUse(ExpressionSyntax expression, SyntaxNodeAnalysisContext context) => expression switch
    {
        SimpleNameSyntax name when !IsInNameOf(name) && MethodNamedBy(name, context) is { } method => TypesOf(method),
        TypeOfExpressionSyntax handed when IsHandedOn(handed) && context.SemanticModel.GetSymbolInfo(handed.Type, context.CancellationToken).Symbol is INamedTypeSymbol type => [type],
        BaseObjectCreationExpressionSyntax created when IsPutToUse(created)
            && context.SemanticModel.GetTypeInfo(created, context.CancellationToken).Type is INamedTypeSymbol type => [type, .. type.TypeArguments.OfType<INamedTypeSymbol>()],
        _ => [],
    };

    private static IMethodSymbol? MethodNamedBy(SimpleNameSyntax name, SyntaxNodeAnalysisContext context)
    {
        var info = context.SemanticModel.GetSymbolInfo(name, context.CancellationToken);
        return info.Symbol as IMethodSymbol ?? info.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();
    }

    private static IEnumerable<INamedTypeSymbol> TypesOf(IMethodSymbol method) =>
    [
        .. method.TypeArguments.OfType<INamedTypeSymbol>(),
        .. method.ContainingType is { } owner && method.IsStatic && !method.IsExtensionMethod
            ? [owner, .. owner.TypeArguments.OfType<INamedTypeSymbol>()]
            : Enumerable.Empty<INamedTypeSymbol>(),
    ];

    private static bool IsInNameOf(SyntaxNode node) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>().Any(call => call.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" });

    private static bool IsPutToUse(ExpressionSyntax created)
    {
        var value = created;
        while (Unwrapped(value) is MemberAccessExpressionSyntax member)
        {
            value = member;
            if (member.Parent is InvocationExpressionSyntax call)
            {
                if (call.ArgumentList.Arguments.Count > 0)
                {
                    return true;
                }

                value = call;
            }
        }

        return IsHandedOn(value);
    }

    private static SyntaxNode? Unwrapped(SyntaxNode value)
    {
        while (value.Parent is ParenthesizedExpressionSyntax or CastExpressionSyntax or ConditionalExpressionSyntax or PostfixUnaryExpressionSyntax or SwitchExpressionArmSyntax or SwitchExpressionSyntax
            || value.Parent.IsKind(SyntaxKind.CoalesceExpression) || value.Parent.IsKind(SyntaxKind.AsExpression))
        {
            value = value.Parent;
        }

        return value.Parent;
    }

    private static bool IsHandedOn(ExpressionSyntax expression)
    {
        return Unwrapped(expression) switch
        {
            ArgumentSyntax or InitializerExpressionSyntax or ExpressionElementSyntax or EqualsValueClauseSyntax => true,
            ReturnStatementSyntax or YieldStatementSyntax or ArrowExpressionClauseSyntax or LambdaExpressionSyntax => true,
            AssignmentExpressionSyntax assignment => assignment.Left is not IdentifierNameSyntax { Identifier.ValueText: "_" },
            _ => false,
        };
    }

    private static void CollectDeclaredHandlers(SyntaxNodeAnalysisContext context, ConcurrentDictionary<ISymbol, bool> registered)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method
            || !IsHandlerDeclaration(method))
        {
            return;
        }

        foreach (var type in method.TypeArguments.OfType<INamedTypeSymbol>())
        {
            registered.TryAdd(type.OriginalDefinition, value: true);
        }
    }

    private static bool IsHandlerDeclaration(IMethodSymbol method) =>
        string.Equals(method.Name, HandlerDeclaration, StringComparison.Ordinal)
        && string.Equals(method.ContainingType?.Name, MessagingRoutes, StringComparison.Ordinal)
        && string.Equals(method.ContainingAssembly?.Name, MessagingPackage, StringComparison.Ordinal);

    private static bool IsEndpoint(INamedTypeSymbol type, ImmutableHashSet<INamedTypeSymbol> contracts) =>
        type.TypeKind is TypeKind.Class or TypeKind.Struct
        && !type.IsAbstract
        && type.AllInterfaces.Any(contract => contracts.Contains(contract.OriginalDefinition));

    private static bool IsHandler(INamedTypeSymbol type)
    {
        if (type.TypeKind != TypeKind.Class || (type.IsAbstract && !type.IsStatic) || HasWolverineAttribute(type, "WolverineIgnoreAttribute"))
        {
            return false;
        }

        if (type.AllInterfaces.Any(contract => IsWolverineType(contract, "IWolverineHandler"))
            || HasWolverineAttribute(type, "WolverineHandlerAttribute"))
        {
            return true;
        }

        for (var baseType = type.BaseType; baseType is not null; baseType = baseType.BaseType)
        {
            if (IsWolverineType(baseType, "Saga"))
            {
                return true;
            }
        }

        var conventionalName = type.Name.EndsWith("Handler", StringComparison.Ordinal) || type.Name.EndsWith("Consumer", StringComparison.Ordinal);
        return conventionalName && type.GetMembers().OfType<IMethodSymbol>().Any(method =>
            method.DeclaredAccessibility == Accessibility.Public && _handlerMethods.Contains(method.Name));
    }

    private static bool HasWolverineAttribute(INamedTypeSymbol type, string name) =>
        type.GetAttributes().Any(attribute => attribute.AttributeClass is { } attributeClass && IsWolverineType(attributeClass, name));

    private static bool IsWolverineType(INamedTypeSymbol type, string name) =>
        string.Equals(type.Name, name, StringComparison.Ordinal) && string.Equals(type.ContainingAssembly?.Name, Wolverine, StringComparison.Ordinal);

    private static void Report(
        CompilationAnalysisContext context,
        ConcurrentBag<INamedTypeSymbol> candidates,
        ConcurrentDictionary<ISymbol, bool> referenced,
        DiagnosticDescriptor descriptor)
    {
        foreach (var type in candidates.Distinct<INamedTypeSymbol>(comparer: SymbolEqualityComparer.Default))
        {
            if (!referenced.ContainsKey(type.OriginalDefinition))
            {
                var location = type.Locations.FirstOrDefault(candidate => candidate.IsInSource) ?? Location.None;
                context.ReportDiagnostic(Diagnostic.Create(descriptor, location, type.Name));
            }
        }
    }
}
