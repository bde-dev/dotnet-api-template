using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class IgnoreQueryFiltersTests
{
    [Theory]
    [InlineData("rows.IgnoreQueryFilters()")]
    [InlineData("rows.IgnoreQueryFilters(new[] { \"Owner\" })")]
    [InlineData("EntityFrameworkQueryableExtensions.IgnoreQueryFilters(rows)")]
    public async Task ADirectIgnoreQueryFiltersFailsInAService(string call)
    {
        var diagnostics = await Analyze(new HouseProject(), call);

        var message = Found.Single(diagnostics, "BDE0007").GetMessage(CultureInfo.InvariantCulture);
        Assert.StartsWith("A direct IgnoreQueryFilters (EntityFrameworkQueryableExtensions.IgnoreQueryFilters) is not used here", message, StringComparison.Ordinal);
        Assert.EndsWith(": call AcrossOwners() from BdeDev.Ownership, the one opt-out that reads across owners", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADirectIgnoreQueryFiltersFailsInATestProject()
    {
        var diagnostics = await Analyze(new HouseProject("Plain.Demo.Api.Tests").Reference(Fakes.Xunit), "rows.IgnoreQueryFilters()");

        Assert.Equal(["BDE0007"], Found.Ids(diagnostics));
    }

    [Fact]
    public async Task ABdeDevPackageMayCallIgnoreQueryFilters() =>
        Assert.Empty(await Analyze(new HouseProject("BdeDev.Ownership").Setting("BdeDevVersion", "1.0.0"), "rows.IgnoreQueryFilters()"));

    [Fact]
    public async Task AServiceNamedLikeAPackageIsStillAService() =>
        Assert.Equal(["BDE0007"], Found.Ids(await Analyze(new HouseProject("BdeDev.Orders"), "rows.IgnoreQueryFilters()")));

    [Fact]
    public async Task AQueryWithItsFiltersBuilds() => Assert.Empty(await Analyze(new HouseProject(), "rows.Where(row => row > 0)"));

    private static Task<ImmutableArray<Diagnostic>> Analyze(HouseProject project, string call) =>
        project
            .Reference(Fakes.EntityFramework)
            .Source("Features/Todos/Reads.cs", $$"""
                using System.Linq;
                using Microsoft.EntityFrameworkCore;

                namespace Plain.Demo.Api.Features.Todos;

                public static class Reads
                {
                    public static IQueryable<int> All(IQueryable<int> rows) => {{call}};
                }
                """)
            .AnalyzeAsync(new BannedConstructAnalyzer(), TestContext.Current.CancellationToken);
}
