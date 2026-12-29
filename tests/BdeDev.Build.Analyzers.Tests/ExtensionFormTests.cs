namespace BdeDev.Build.Analyzers.Tests;

public sealed class ExtensionFormTests
{
    [Fact]
    public async Task ABlockOfInstanceMethodsFails()
    {
        var diagnostics = await Analyze("""
            extension(string value)
            {
                public bool IsBlank() => value.Trim().Length == 0;

                public string Shout() => value.ToUpperInvariant();
            }
            """);

        Assert.Contains("'this string'", Found.Single(diagnostics, "BDE0011").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("extension(string value)\n{\n    public bool IsBlank => value.Trim().Length == 0;\n}")]
    [InlineData("extension(string)\n{\n    public static string Blank() => \"\";\n}")]
    [InlineData("extension(string value)\n{\n    public bool IsBlank => value.Trim().Length == 0;\n\n    public string Shout() => value.ToUpperInvariant();\n}")]
    [InlineData("public static bool IsBlank(this string value) => value.Trim().Length == 0;")]
    public async Task PropertiesStaticMembersAndClassicMethodsBuild(string members) =>
        Assert.Empty(await Analyze(members));

    private static Task<System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> Analyze(string members) =>
        new HouseProject()
            .Source("Extensions/StringExtensions.cs", $$"""
                namespace Plain.Demo.Api.Extensions;

                public static class StringExtensions
                {
                {{members}}
                }
                """)
            .AnalyzeAsync(new ExtensionFormAnalyzer(), TestContext.Current.CancellationToken);
}
