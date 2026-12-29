namespace BdeDev.Build.Analyzers.Tests;

public sealed class SettingsBuildTests : IDisposable
{
    private const string Clock = """
        namespace Fixture.Api;

        public sealed class Clock
        {
            public string? Zone { get; set; }
        }

        """;

    private readonly BuildFixture _fixture = new();

    [Fact]
    public async Task EverySettingThatSwitchesRulesOffFailsWhereverItIsWritten()
    {
        _fixture
            .Write("Directory.Build.props", """
                <Project>
                  <PropertyGroup>
                    <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
                  </PropertyGroup>
                </Project>
                """)
            .Write(".globalconfig", "is_global = true\n\n[/nowhere/Legacy.cs]\ngenerated_code = true\n")
            .Project(
                "Fixture.Api",
                properties: """
                    <EnableNETAnalyzers>false</EnableNETAnalyzers>
                    <AnalysisLevel>latest-minimum</AnalysisLevel>
                    <Nullable>annotations</Nullable>
                    <WarningsNotAsErrors>CS0618</WarningsNotAsErrors>
                    """)
            .Write("Fixture.Api/Clock.cs", "#nullable disable warnings\n" + Clock);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.Contains("Directory.Build.props(3,1): error BDE0015", Assert.Single(result.Errors("BDE0015"), line => line.Contains("TreatWarningsAsErrors", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains(result.Errors("BDE0015"), line => line.Contains("WarningsNotAsErrors 'CS0618'", StringComparison.Ordinal));
        Assert.Contains("EnableNETAnalyzers 'false'", Assert.Single(result.Errors("BDE0016")), StringComparison.Ordinal);
        Assert.Contains("AnalysisLevel 'latest-minimum'", Assert.Single(result.Errors("BDE0017")), StringComparison.Ordinal);
        Assert.Contains(".globalconfig(4,1): error BDE0018", Assert.Single(result.Errors("BDE0018")), StringComparison.Ordinal);
        Assert.Contains("Clock.cs(1,1): error BDE0019", Assert.Single(result.Errors("BDE0019")), StringComparison.Ordinal);
        Assert.Contains("Nullable 'annotations'", Assert.Single(result.Errors("BDE0020")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASettingFromOutsideTheServiceFilesFailsOnItsEvaluatedValue()
    {
        _fixture.Project("Fixture.Api").Write("Fixture.Api/Clock.cs", Clock);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken, "EnforceCodeStyleInBuild=false");

        Assert.Contains("CSC : error BDE0016: Remove EnforceCodeStyleInBuild 'false'", Assert.Single(result.Errors("BDE0016")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RaisingTheLevelBuildsWithNoWarnings()
    {
        _fixture.Project("Fixture.Api", properties: "<AnalysisLevel>latest-all</AnalysisLevel>").Write("Fixture.Api/Clock.cs", Clock);

        var result = await _fixture.BuildAsync("Fixture.Api", TestContext.Current.CancellationToken);

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(0, result.Warnings);
    }

    public void Dispose() => _fixture.Dispose();
}
