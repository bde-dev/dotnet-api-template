using System.Globalization;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class GeneratedCodeKeyTests
{
    [Theory]
    [InlineData("/src/.editorconfig", "root = true\n\n[Legacy/*.cs]\ngenerated_code = true\n")]
    [InlineData("/src/.globalconfig", "is_global = true\n\n[/src/Plain.Demo.Api/Legacy.cs]\nGENERATED_CODE = TRUE\n")]
    public async Task MarkingFilesGeneratedInAServiceConfigFails(string path, string text)
    {
        var diagnostics = await Analyze(path, text);

        var found = Found.Single(diagnostics, "BDE0018");
        Assert.Equal(4, Found.Line(found));
        Assert.Contains("generated", found.GetMessage(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("root = true\n\n[*.cs]\ngenerated_code = false\n")]
    [InlineData("root = true\n\n[*.cs]\n# generated_code = true\n")]
    public async Task UnmarkedOrCommentedOutBuilds(string text) => Assert.Empty(await Analyze("/src/.editorconfig", text));

    private static Task<System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> Analyze(string path, string text) =>
        new HouseProject()
            .Source("Clock.cs", "namespace Plain.Demo.Api;\n\npublic sealed class Clock { }\n")
            .AdditionalFile(path, text, "AnalyzerConfig")
            .AnalyzeAsync(new ConfigSuppressionAnalyzer(), TestContext.Current.CancellationToken);
}
