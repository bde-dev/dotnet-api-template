using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class BannedConstructTests
{
    private const string Clock = "namespace Plain.Demo.Api;\n\npublic sealed class Clock { }\n";

    [Fact]
    public void TheShippedListHoldsTheNotUsedHereRowsAndTheOwnershipOptOut()
    {
        var labels = BannedConstructList.All.Select(entry => entry.Label).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

        Assert.Equal(
            ["A direct IgnoreQueryFilters", "A repository layer", "MediatR", "Reflection scanning", "Result<T> error plumbing", "Scrutor"],
            labels,
            StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("kind | target")]
    [InlineData(BannedConstructList.Header + "\npackage | MediatR | MediatR | all | do this")]
    [InlineData(BannedConstructList.Header + "\nnamespace | MediatR | MediatR | all | do this | because")]
    [InlineData(BannedConstructList.Header + "\npackage | MediatR | MediatR | tests | do this | because")]
    [InlineData(BannedConstructList.Header + "\npackage | MediatR | MediatR | all |  | because")]
    public void AMalformedListIsRejected(string text) =>
        Assert.Throws<InvalidOperationException>(() => BannedConstructList.Parse(text));

    [Theory]
    [MemberData(nameof(BannedPackages))]
    public async Task BannedPackagesFail(MetadataReference package, string expected)
    {
        var diagnostics = await new HouseProject().Source("Clock.cs", Clock).Reference(package)
            .AnalyzeAsync(new BannedConstructAnalyzer(), TestContext.Current.CancellationToken);

        Assert.StartsWith(expected + " is not used here", Found.Single(diagnostics, "BDE0006").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    public static TheoryData<MetadataReference, string> BannedPackages() => new()
    {
        { Fakes.MediatR, "MediatR" },
        { Fakes.MediatRContracts, "MediatR (MediatR.Contracts)" },
        { Fakes.Scrutor, "Scrutor" },
    };

    [Fact]
    public async Task APackageThatOnlySharesAPrefixBuilds()
    {
        var diagnostics = await new HouseProject().Source("Clock.cs", Clock).Reference(Fakes.MediatRLookalike)
            .AnalyzeAsync(new BannedConstructAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData("typeof(Clock).Assembly.GetTypes()", "Assembly.GetTypes")]
    [InlineData("typeof(Clock).Assembly.GetExportedTypes()", "Assembly.GetExportedTypes")]
    [InlineData("typeof(Clock).Assembly.DefinedTypes", "Assembly.DefinedTypes")]
    [InlineData("typeof(Clock).Assembly.ExportedTypes", "Assembly.ExportedTypes")]
    [InlineData("typeof(Clock).Module.GetTypes()", "Module.GetTypes")]
    [InlineData("new System.Func<System.Type[]>(typeof(Clock).Assembly.GetTypes)", "Assembly.GetTypes")]
    public async Task ReflectionScanningFailsInANonTestProject(string expression, string member)
    {
        var diagnostics = await new HouseProject().Source("Clock.cs", Scanning(expression))
            .AnalyzeAsync(new BannedConstructAnalyzer(), TestContext.Current.CancellationToken);

        Assert.StartsWith($"Reflection scanning ({member})", Found.Single(diagnostics, "BDE0007").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReflectionScanningBuildsInATestProject()
    {
        var diagnostics = await new HouseProject("Plain.Demo.Api.Tests").Reference(Fakes.Xunit)
            .Source("Clock.cs", Scanning("typeof(Clock).Assembly.GetTypes()"))
            .AnalyzeAsync(new BannedConstructAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task ReflectionThatDoesNotScanBuilds()
    {
        var diagnostics = await new HouseProject().Source("Clock.cs", Scanning("typeof(Clock).Assembly.GetName()"))
            .AnalyzeAsync(new BannedConstructAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData("public sealed class TodoRepository { }", "A repository layer (TodoRepository)")]
    [InlineData("public interface ITodoRepository { }", "A repository layer (ITodoRepository)")]
    [InlineData("public sealed class Result<T> { }", "Result<T> error plumbing (Result)")]
    [InlineData("public readonly record struct Result<TValue, TError>(TValue Value, TError Error);", "Result<T> error plumbing (Result)")]
    public async Task BannedDeclarationsFail(string declaration, string expected)
    {
        var diagnostics = await new HouseProject().Source("Data.cs", "namespace Plain.Demo.Api;\n\n" + declaration)
            .AnalyzeAsync(new BannedConstructAnalyzer(), TestContext.Current.CancellationToken);

        Assert.StartsWith(expected, Found.Single(diagnostics, "BDE0007").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AReferencedResultTypeFails()
    {
        var diagnostics = await new HouseProject().Reference(Fakes.Outcomes)
            .Source("Clock.cs", "namespace Plain.Demo.Api;\n\npublic sealed class Clock { public Outcomes.Result<int>? Last { get; set; } }\n")
            .AnalyzeAsync(new BannedConstructAnalyzer(), TestContext.Current.CancellationToken);

        Assert.StartsWith("Result<T> error plumbing (Outcomes.Result)", Found.Single(diagnostics, "BDE0007").GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CleanDeclarationsBuild()
    {
        var diagnostics = await new HouseProject().Source("Data.cs", """
            namespace Plain.Demo.Api;

            public sealed class TodoStore { }

            public sealed class Result { }

            public sealed class Results<T1, T2> { }

            public sealed class RepositoryOptions { }
            """)
            .AnalyzeAsync(new BannedConstructAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    private static string Scanning(string expression) => $$"""
        namespace Plain.Demo.Api;

        public sealed class Clock
        {
            public static object Scan() => {{expression}};
        }
        """;
}
