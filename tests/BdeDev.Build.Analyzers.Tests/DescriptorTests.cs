using BdeDev.Build.CodeFixes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class DescriptorTests
{
    private static readonly DiagnosticAnalyzer[] _analyzers =
    [
        new CommentAnalyzer(),
        new SuppressionAnalyzer(),
        new ConfigSuppressionAnalyzer(),
        new BannedConstructAnalyzer(),
        new RegistrationAnalyzer(),
        new OwnNamespaceAnalyzer(),
        new ExtensionFormAnalyzer(),
        new HouseBuildAnalyzer(),
        new RuleSetSettingsAnalyzer(),
        new RawSqlAnalyzer(),
    ];

    [Fact]
    public void EveryHouseDiagnosticIsAnErrorThatCannotBeConfigured()
    {
        var descriptors = _analyzers.SelectMany(analyzer => analyzer.SupportedDiagnostics).ToList();

        Assert.Equal(20, descriptors.Select(descriptor => descriptor.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(descriptors, descriptor =>
        {
            Assert.StartsWith("BDE", descriptor.Id, StringComparison.Ordinal);
            Assert.Equal(DiagnosticSeverity.Error, descriptor.DefaultSeverity);
            Assert.True(descriptor.IsEnabledByDefault);
            Assert.Contains(WellKnownDiagnosticTags.NotConfigurable, descriptor.CustomTags, StringComparer.Ordinal);
        });
    }

    [Fact]
    public void CompilationWideDiagnosticsAreTaggedAsCompilationEnd()
    {
        var ends = _analyzers
            .SelectMany(analyzer => analyzer.SupportedDiagnostics)
            .Where(descriptor => descriptor.CustomTags.Contains(WellKnownDiagnosticTags.CompilationEnd, StringComparer.Ordinal))
            .Select(descriptor => descriptor.Id)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            ["BDE0006", "BDE0008", "BDE0009", "BDE0012", "BDE0015", "BDE0016", "BDE0017", "BDE0020", "BDE0023"], ends, StringComparer.Ordinal);
    }

    [Fact]
    public void TheCodeFixRemovesWhatTheCommentRuleReports() =>
        Assert.Equal([HouseDiagnostics.Comment.Id], new CommentRemovalCodeFix().FixableDiagnosticIds, StringComparer.Ordinal);
}
