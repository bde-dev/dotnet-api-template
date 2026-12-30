using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BdeDev.Build.Analyzers;

internal static class PutToUse
{
    internal static IEnumerable<INamedTypeSymbol> TypesIn(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken) => expression switch
    {
        SimpleNameSyntax name when !IsInNameOf(name) && MethodNamedBy(name, model, cancellationToken) is { } method && !ComesFromObject(method) =>
        [
            .. method.TypeArguments.OfType<INamedTypeSymbol>(),
            .. method.IsExtensionMethod ? [] : WithArguments(method.ContainingType),
            .. ReceiverOf(name) is { } receiver ? WithArguments(model.GetTypeInfo(receiver, cancellationToken).Type) : [],
        ],
        TypeOfExpressionSyntax handed when !IsDropped(handed, model, cancellationToken) => WithArguments(model.GetSymbolInfo(handed.Type, cancellationToken).Symbol),
        BaseObjectCreationExpressionSyntax created when !IsDropped(created, model, cancellationToken) => WithArguments(model.GetTypeInfo(created, cancellationToken).Type),
        _ => [],
    };

    private static bool IsDropped(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken)
    {
        SyntaxNode value = expression;
        while (!IsGivenArguments(value))
        {
            switch (value.Parent)
            {
                case ExpressionStatementSyntax:
                    return true;
                case AssignmentExpressionSyntax assignment when assignment.Right == value:
                    return assignment.Left is IdentifierNameSyntax { Identifier.ValueText: "_" };
                case MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call } member when member.Expression == value:
                    if (!CallsAMethodOfObject(member.Name, model, cancellationToken))
                    {
                        return false;
                    }

                    value = call;
                    break;
                case ConditionalAccessExpressionSyntax conditional when conditional.Expression == value
                    && conditional.WhenNotNull.DescendantNodesAndSelf().OfType<MemberBindingExpressionSyntax>().Any(member =>
                        member.Parent is InvocationExpressionSyntax && !CallsAMethodOfObject(member.Name, model, cancellationToken)):
                    return false;
                case { } parent when CarriesItsParts(parent):
                    value = parent;
                    break;
                default:
                    return false;
            }
        }

        return false;
    }

    private static bool IsGivenArguments(SyntaxNode value) =>
        value is BaseObjectCreationExpressionSyntax { ArgumentList.Arguments.Count: > 0 };

    private static bool CarriesItsParts(SyntaxNode node) => node
        is ParenthesizedExpressionSyntax or CastExpressionSyntax or ConditionalExpressionSyntax or PostfixUnaryExpressionSyntax
        or SwitchExpressionArmSyntax or SwitchExpressionSyntax or BinaryExpressionSyntax or AwaitExpressionSyntax
        or MemberAccessExpressionSyntax or ConditionalAccessExpressionSyntax or ElementAccessExpressionSyntax or WithExpressionSyntax
        or InterpolationSyntax or InterpolatedStringExpressionSyntax
        or TupleExpressionSyntax or ArgumentSyntax { Parent: TupleExpressionSyntax }
        or AnonymousObjectMemberDeclaratorSyntax or AnonymousObjectCreationExpressionSyntax
        or CollectionElementSyntax or CollectionExpressionSyntax
        or InitializerExpressionSyntax or ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax or BaseObjectCreationExpressionSyntax;

    private static bool CallsAMethodOfObject(SimpleNameSyntax name, SemanticModel model, CancellationToken cancellationToken) =>
        MethodNamedBy(name, model, cancellationToken) is { } method && ComesFromObject(method);

    private static bool ComesFromObject(IMethodSymbol method)
    {
        var declared = method;
        while (declared.OverriddenMethod is { } overridden)
        {
            declared = overridden;
        }

        return declared.ContainingType?.SpecialType == SpecialType.System_Object;
    }

    private static IMethodSymbol? MethodNamedBy(SimpleNameSyntax name, SemanticModel model, CancellationToken cancellationToken)
    {
        var info = model.GetSymbolInfo(name, cancellationToken);
        return info.Symbol as IMethodSymbol ?? info.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();
    }

    private static ExpressionSyntax? ReceiverOf(SimpleNameSyntax name) => name.Parent switch
    {
        MemberAccessExpressionSyntax member when member.Name == name => member.Expression,
        MemberBindingExpressionSyntax binding => binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault()?.Expression,
        _ => null,
    };

    private static IEnumerable<INamedTypeSymbol> WithArguments(ISymbol? type) =>
        type is INamedTypeSymbol named ? [named, .. named.TypeArguments.OfType<INamedTypeSymbol>()] : [];

    private static bool IsInNameOf(SyntaxNode node) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>().Any(call => call.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" });
}
