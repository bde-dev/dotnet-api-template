namespace BdeDev.Build.Analyzers.Tests;

public sealed class HouseBuildTests
{
    private const string Clock = "namespace Plain.Demo.Api;\n\npublic sealed class Clock { }\n";

    [Fact]
    public async Task ACompilationWithTheHouseBuildFilesBuilds()
    {
        var diagnostics = await new HouseProject().Source("Clock.cs", Clock)
            .AnalyzeAsync(new HouseBuildAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }
}
