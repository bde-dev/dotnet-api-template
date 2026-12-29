using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers.Tests.Infrastructure;

internal static class Found
{
    public static IReadOnlyList<string> Ids(ImmutableArray<Diagnostic> diagnostics) =>
        [.. diagnostics.Select(diagnostic => diagnostic.Id).Order(StringComparer.Ordinal)];

    public static Diagnostic Single(ImmutableArray<Diagnostic> diagnostics, string id) =>
        Assert.Single(diagnostics, diagnostic => string.Equals(diagnostic.Id, id, StringComparison.Ordinal));

    public static int Line(Diagnostic diagnostic) => diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1;
}
