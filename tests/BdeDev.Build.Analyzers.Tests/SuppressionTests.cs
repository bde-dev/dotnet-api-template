namespace BdeDev.Build.Analyzers.Tests;

public sealed class SuppressionTests
{
    [Fact]
    public async Task PragmaWarningDisableFails()
    {
        var diagnostics = await Analyze("""
            namespace Plain.Demo.Api;

            #pragma warning disable CA1822
            public sealed class Clock
            {
                public int Now() => 0;
            }
            #pragma warning restore CA1822
            """);

        Assert.Equal(3, Found.Line(Found.Single(diagnostics, "BDE0002")));
    }

    [Fact]
    public async Task PragmaWarningRestoreAloneBuilds()
    {
        var diagnostics = await Analyze("""
            namespace Plain.Demo.Api;

            #pragma warning restore CA1822
            public sealed class Clock { }
            """);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData("[SuppressMessage(\"Performance\", \"CA1822\")]\npublic sealed class Clock { }", "SuppressMessage")]
    [InlineData("[UnconditionalSuppressMessage(\"Trimming\", \"IL2026\")]\npublic sealed class Clock { }", "UnconditionalSuppressMessage")]
    [InlineData("[assembly: SuppressMessage(\"Performance\", \"CA1822\")]\npublic sealed class Clock { }", "SuppressMessage")]
    [InlineData("public sealed class Clock { [SuppressMessageAttribute(\"Performance\", \"CA1822\")] public int Now() => 0; }", "SuppressMessage")]
    public async Task SuppressionAttributesFail(string declaration, string attribute)
    {
        var diagnostics = await Analyze($"""
            using System.Diagnostics.CodeAnalysis;

            {declaration}
            """);

        Assert.Contains($"[{attribute}]", Found.Single(diagnostics, "BDE0003").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAliasedSuppressionAttributeFails()
    {
        var diagnostics = await Analyze("""
            using Quiet = System.Diagnostics.CodeAnalysis.SuppressMessageAttribute;

            [Quiet("Performance", "CA1822")]
            public sealed class Clock { }
            """);

        Assert.Equal(["BDE0003"], Found.Ids(diagnostics));
    }

    [Fact]
    public async Task OtherAttributesAndLookalikesBuild()
    {
        var diagnostics = await Analyze("""
            namespace Plain.Demo.Api;

            [System.AttributeUsage(System.AttributeTargets.Class)]
            public sealed class SuppressMessageAttribute : System.Attribute { }

            [SuppressMessage]
            [System.Obsolete("Use Timer.")]
            public sealed class Clock { }
            """);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task SourceGeneratorOutputIsSkipped()
    {
        var diagnostics = await new HouseProject()
            .GeneratorOutput("""
                #pragma warning disable CS1591
                [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0001")]
                public sealed class Emitted { }
                """)
            .AnalyzeAsync(new SuppressionAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    private static Task<System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> Analyze(string source) =>
        new HouseProject()
            .Source("Clock.cs", source)
            .AnalyzeAsync(new SuppressionAnalyzer(), TestContext.Current.CancellationToken);
}
