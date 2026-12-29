using System.Globalization;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class NullableDirectiveTests
{
    [Theory]
    [InlineData("#nullable disable", "#nullable disable:")]
    [InlineData("#nullable disable warnings", "#nullable disable warnings:")]
    [InlineData("#nullable disable annotations", "#nullable disable annotations:")]
    public async Task NullableDisableInAnyFormFails(string directive, string expected)
    {
        var diagnostics = await Analyze(directive);

        Assert.Contains(expected, Found.Single(diagnostics, "BDE0019").GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("#nullable enable")]
    [InlineData("#nullable restore")]
    [InlineData("#nullable enable warnings")]
    public async Task NullableEnableAndRestoreBuild(string directive) => Assert.Empty(await Analyze(directive));

    [Fact]
    public async Task SourceGeneratorOutputIsSkipped()
    {
        var diagnostics = await new HouseProject()
            .GeneratorOutput("#nullable disable\npublic sealed class Emitted { }\n")
            .AnalyzeAsync(new SuppressionAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    private static Task<System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> Analyze(string directive) =>
        new HouseProject()
            .Source("Clock.cs", $"{directive}\nnamespace Plain.Demo.Api;\n\npublic sealed class Clock {{ public string? Name {{ get; set; }} }}\n")
            .AnalyzeAsync(new SuppressionAnalyzer(), TestContext.Current.CancellationToken);
}
