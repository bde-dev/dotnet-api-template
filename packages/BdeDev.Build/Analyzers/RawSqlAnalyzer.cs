using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace BdeDev.Build.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RawSqlAnalyzer : DiagnosticAnalyzer
{
    private const string EfNamespace = "Microsoft.EntityFrameworkCore";
    private const string SqlParameter = "sql";

    private static readonly ImmutableDictionary<string, string> _parameterisedForms = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ExecuteSqlRaw"] = "ExecuteSql",
        ["ExecuteSqlRawAsync"] = "ExecuteSqlAsync",
        ["FromSqlRaw"] = "FromSql",
        ["SqlQueryRaw"] = "SqlQuery",
    }.ToImmutableDictionary(StringComparer.Ordinal);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [HouseDiagnostics.RawSqlNotConstant];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        if (!_parameterisedForms.TryGetValue(method.Name, out var parameterised)
            || !string.Equals(method.ContainingNamespace?.ToDisplayString(), EfNamespace, StringComparison.Ordinal)
            || !HouseScope.IsHandWritten(invocation.Syntax.SyntaxTree, context.Options))
        {
            return;
        }

        var sql = invocation.Arguments.FirstOrDefault(argument =>
            string.Equals(argument.Parameter?.Name, SqlParameter, StringComparison.Ordinal));
        if (sql is null || !NeedsHouseRule(Unwrapped(sql.Value)))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(HouseDiagnostics.RawSqlNotConstant, sql.Syntax.GetLocation(), method.Name, parameterised));
    }

    private static bool NeedsHouseRule(IOperation text) =>
        !text.ConstantValue.HasValue
        && text is not IInterpolatedStringOperation
        && text is not IBinaryOperation { OperatorKind: BinaryOperatorKind.Add };

    private static IOperation Unwrapped(IOperation operation)
    {
        var current = operation;
        while (current is IConversionOperation { IsImplicit: true } conversion)
        {
            current = conversion.Operand;
        }

        return current;
    }
}
