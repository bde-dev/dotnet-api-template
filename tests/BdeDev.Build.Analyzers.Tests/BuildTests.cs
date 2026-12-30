namespace BdeDev.Build.Analyzers.Tests;

public sealed class BuildTests : IDisposable
{
    private const string Slugs = """
        using System.Text.RegularExpressions;

        namespace Fixture.Api;

        public static partial class Slugs
        {
            public static bool IsSlug(string value) => Pattern().IsMatch(value);

            [GeneratedRegex("^[a-z0-9-]+$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
            private static partial Regex Pattern();
        }

        """;

    private const string PascalCaseConvention = "each dot-separated part of a project name is an upper-case letter followed by letters and digits only, as in MyApi, Acme.Orders or AcmeAPI.";

    private readonly BuildFixture _fixture = new();

    [Fact]
    public async Task ACleanProjectBuildsWithNoWarningsAndItsGeneratedCodeIsSkipped()
    {
        _fixture.Project("Fixture.Api").Write("Fixture.Api/Slugs.cs", Slugs);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(0, result.Warnings);
    }

    [Fact]
    public async Task NoRouteLowersAHouseDiagnosticInARealBuild()
    {
        _fixture
            .Project("Fixture.Api", properties: "<NoWarn>$(NoWarn);BDE0001</NoWarn>")
            .Write("Fixture.Api/.editorconfig", """
                [*.cs]
                dotnet_diagnostic.BDE0001.severity = none
                dotnet_analyzer_diagnostic.category-BdeDev.House.severity = none
                """)
            .Write("Fixture.Api/Slugs.cs", "#pragma warning disable BDE0001\n// a note\n" + Slugs);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Single(result.Errors("BDE0001"));
        Assert.Single(result.Errors("BDE0002"));
        Assert.Single(result.Errors("BDE0004"));
        Assert.Equal(2, result.Errors("BDE0005").Count);
    }

    [Fact]
    public async Task AServicesOwnConfigFilesAreScannedAndThePackagesAreNot()
    {
        _fixture
            .Write("Directory.Build.props", """
                <Project>
                  <PropertyGroup>
                    <NoWarn>$(NoWarn);CA1822</NoWarn>
                  </PropertyGroup>
                </Project>
                """)
            .Write(".globalconfig", "is_global = true\ndotnet_diagnostic.CA1822.severity = none\n")
            .Project("Fixture.Api")
            .Write("Fixture.Api/Slugs.cs", Slugs);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.Contains("Directory.Build.props(3,1): error BDE0004", Assert.Single(result.Errors("BDE0004")), StringComparison.Ordinal);
        Assert.Contains(".globalconfig(2,1): error BDE0005", Assert.Single(result.Errors("BDE0005")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherCheckoutNestedInTheServicesOwnIsNotScanned()
    {
        const string suppressed = "<Project><PropertyGroup><NoWarn>CA1822</NoWarn></PropertyGroup></Project>";
        _fixture
            .Write("Directory.Build.props", "<Project />")
            .Write(".worktrees/other/.git", "gitdir: elsewhere\n")
            .Write(".worktrees/other/Directory.Build.props", suppressed)
            .Write(".worktrees/other/src/Other.Api/Other.Api.csproj", suppressed)
            .Write("tools/clone/.git/HEAD", "ref: refs/heads/main\n")
            .Write("tools/clone/build/Clone.targets", suppressed)
            .Project("Fixture.Api")
            .Write("Fixture.Api/Slugs.cs", Slugs);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(0, result.Warnings);
    }

    [Theory]
    [InlineData("eng/Shared.props")]
    [InlineData("$(MSBuildThisFileDirectory)eng/Shared.props")]
    public async Task AFileTheBuildImportsFromANestedCheckoutIsScanned(string import)
    {
        _fixture
            .Write("Directory.Build.props", $"""<Project><Import Project="{import}" /></Project>""")
            .Write("eng/.git", "gitdir: ../.git/modules/eng\n")
            .Write("eng/Shared.props", "<Project><PropertyGroup><NoWarn>$(NoWarn);CA1822</NoWarn></PropertyGroup></Project>")
            .Write("eng/Unused.props", "<Project><PropertyGroup><NoWarn>CA1823</NoWarn></PropertyGroup></Project>")
            .Project("Fixture.Api")
            .Write("Fixture.Api/Slugs.cs", Slugs);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.Contains("eng/Shared.props(1,1)", Assert.Single(result.Errors("BDE0004")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryMSBuildFileOfTheServicesOwnCheckoutIsScannedEvenWhenNothingImportsIt()
    {
        const string suppressed = "<Project><PropertyGroup><NoWarn>CA1822</NoWarn></PropertyGroup></Project>";
        _fixture
            .Write("Directory.Build.props", "<Project />")
            .Write("tools/clone/.git/HEAD", "ref: refs/heads/main\n")
            .Write("tools/Shared.props", suppressed)
            .Write("legacy/Legacy.csproj", suppressed)
            .Project("Fixture.Api")
            .Write("Fixture.Api/Slugs.cs", Slugs);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.Contains(result.Errors("BDE0004"), line => line.Contains("tools/Shared.props(1,1)", StringComparison.Ordinal));
        Assert.Contains(result.Errors("BDE0004"), line => line.Contains("legacy/Legacy.csproj(1,1)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AHandWrittenFileMarkedAutoGeneratedFails()
    {
        _fixture.Project("Fixture.Api").Write("Fixture.Api/Slugs.cs", "// <auto-generated/>\n" + Slugs);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.Contains("Slugs.cs(1,1): error BDE0001", Assert.Single(result.Errors("BDE0001")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SwitchingAnalyzersOffFails()
    {
        _fixture.Project("Fixture.Api", properties: "<RunAnalyzers>false</RunAnalyzers>").Write("Fixture.Api/Slugs.cs", Slugs);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.Single(result.Errors("BDE0013"));
    }

    [Fact]
    public async Task RemovingTheHouseAnalyzersFails()
    {
        _fixture.Project("Fixture.Api", items: "<Analyzer Remove=\"@(Analyzer)\" />").Write("Fixture.Api/Slugs.cs", Slugs);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.Single(result.Errors("BDE0014"));
    }

    [Theory]
    [InlineData("fixture-api")]
    [InlineData("fixture api")]
    [InlineData("fixture_api")]
    [InlineData("fixtureApi")]
    [InlineData("2faApi")]
    [InlineData("backend")]
    [InlineData("My-Api")]
    [InlineData("My_Api")]
    [InlineData("My Api")]
    [InlineData("Acme.orders")]
    [InlineData("Acme.2fa")]
    [InlineData("Acme..Orders")]
    [InlineData("Acme.Orders.")]
    [InlineData("my'api")]
    public async Task AProjectNameThatIsNotPascalCaseIsRefusedBeforeAnythingElse(string name)
    {
        _fixture.Project(name).Write($"{name}/Slugs.cs", Slugs);

        var result = await _fixture.BuildAsync(name, TestContext.Current.CancellationToken);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains($"error BDE0022: The project name '{name}' is not PascalCase: {PascalCaseConvention}", Assert.Single(result.Errors("BDE0022")), StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(^|\s)error(?! BDE0022:)( [A-Za-z]+[0-9]+)?\s*:", result.Output);
    }

    [Theory]
    [InlineData("MyApi")]
    [InlineData("Acme.Orders")]
    [InlineData("AcmeAPI")]
    [InlineData("Api2")]
    public async Task APascalCaseProjectNameIsNotRefused(string name)
    {
        _fixture.Project(name).Write($"{name}/Slugs.cs", Slugs.Replace("namespace Fixture.Api;", $"namespace {name};", StringComparison.Ordinal));

        var result = await _fixture.BuildAsync(name, TestContext.Current.CancellationToken);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Empty(result.Errors("BDE0022"));
    }

    [Fact]
    public async Task AProjectReferencesNamespacesAreItsOwn()
    {
        _fixture
            .Project("Fixture.Api")
            .Write("Fixture.Api/Slugs.cs", Slugs)
            .Project("Fixture.Api.Tests", items: "<ProjectReference Include=\"../Fixture.Api/Fixture.Api.csproj\" />")
            .Write("Fixture.Api.Tests/SlugChecks.cs", """
                using Fixture.Api;

                namespace Fixture.Api.Tests;

                public static class SlugChecks
                {
                    public static bool Accepts(string value) => Slugs.IsSlug(value);
                }

                """);

        var result = await _fixture.BuildAsync("Fixture.Api.Tests", TestContext.Current.CancellationToken);

        Assert.Contains("SlugChecks.cs(1,1): error BDE0010", Assert.Single(result.Errors("BDE0010")), StringComparison.Ordinal);
    }

    public void Dispose() => _fixture.Dispose();
}
