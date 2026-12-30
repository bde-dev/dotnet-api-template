using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class RuleSetSettingsTests
{
    private const string ProjectFile = "/src/Plain.Demo.Api/Plain.Demo.Api.csproj";
    private const string Clock = "namespace Plain.Demo.Api;\n\npublic sealed class Clock { }\n";

    [Fact]
    public async Task ThePackagesOwnSettingsBuild() => Assert.Empty(await Analyze(new HouseProject()));

    [Theory]
    [InlineData("TreatWarningsAsErrors", "false", "BDE0015")]
    [InlineData("CodeAnalysisTreatWarningsAsErrors", "false", "BDE0015")]
    [InlineData("WarningsNotAsErrors", "CS0618", "BDE0015")]
    [InlineData("EnableNETAnalyzers", "false", "BDE0016")]
    [InlineData("EnforceCodeStyleInBuild", "false", "BDE0016")]
    [InlineData("AnalysisLevel", "latest-minimum", "BDE0017")]
    [InlineData("AnalysisLevel", "latest", "BDE0017")]
    [InlineData("AnalysisLevel", "none", "BDE0017")]
    [InlineData("AnalysisLevel", "10.0-recommended", "BDE0017")]
    [InlineData("AnalysisLevelSecurity", "none", "BDE0017")]
    [InlineData("AnalysisLevelStyle", "latest-default", "BDE0017")]
    [InlineData("Nullable", "disable", "BDE0020")]
    [InlineData("Nullable", "warnings", "BDE0020")]
    [InlineData("Nullable", "annotations", "BDE0020")]
    public async Task AnEvaluatedSettingThatSwitchesRulesOffFails(string property, string value, string id)
    {
        var diagnostics = await Analyze(new HouseProject().Setting(property, value));

        var found = Found.Single(diagnostics, id);
        Assert.Contains($"{property} '{value}'", found.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.False(found.Location.IsInSource);
    }

    [Fact]
    public async Task ACategoryThatInheritsALoweredCoreLevelIsReportedOnceThroughTheCore()
    {
        var diagnostics = await Analyze(new HouseProject().Setting("AnalysisLevel", "latest-minimum").Setting("AnalysisLevelStyle", "latest-minimum"));

        Assert.Contains("AnalysisLevel 'latest-minimum'", Found.Single(diagnostics, "BDE0017").GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AModeLoweredWithoutALevelSuffixFails()
    {
        var diagnostics = await Analyze(new HouseProject().Setting("AnalysisLevel", "latest").Setting("AnalysisMode", "Minimum"));

        Assert.Equal(["BDE0017"], Found.Ids(diagnostics));
    }

    [Fact]
    public async Task ACategoryModeLoweredUnderACategoryLevelWithoutSuffixFails()
    {
        var diagnostics = await Analyze(new HouseProject().Setting("AnalysisLevelSecurity", "latest").Setting("AnalysisModeSecurity", "None"));

        Assert.Equal(["BDE0017"], Found.Ids(diagnostics));
    }

    [Theory]
    [InlineData("AnalysisLevel", "latest-all")]
    [InlineData("AnalysisLevel", "preview-recommended")]
    [InlineData("AnalysisLevel", "11.0-recommended")]
    [InlineData("AnalysisLevel", "11-All")]
    [InlineData("AnalysisLevelSecurity", "latest-all")]
    [InlineData("AnalysisModeSecurity", "None")]
    [InlineData("EnableNETAnalyzers", "")]
    public async Task SettingsAtOrAboveTheFloorBuild(string property, string value) =>
        Assert.Empty(await Analyze(new HouseProject().Setting(property, value)));

    [Theory]
    [InlineData("<TreatWarningsAsErrors>false</TreatWarningsAsErrors>", "BDE0015")]
    [InlineData("<WarningsNotAsErrors>$(WarningsNotAsErrors);NU1902</WarningsNotAsErrors>", "BDE0015")]
    [InlineData("<EnforceCodeStyleInBuild>false</EnforceCodeStyleInBuild>", "BDE0016")]
    [InlineData("<EnableNETAnalyzers>false</EnableNETAnalyzers>", "BDE0016")]
    [InlineData("<AnalysisLevel>latest</AnalysisLevel>", "BDE0017")]
    [InlineData("<AnalysisModeSecurity>None</AnalysisModeSecurity>", "BDE0017")]
    [InlineData("<nullable>disable</nullable>", "BDE0020")]
    public async Task ASettingWrittenInAServiceFileFailsOnItsLineEvenWhenThePackageOverridesIt(string element, string id)
    {
        var diagnostics = await Analyze(new HouseProject().AdditionalFile(ProjectFile, Project(element), "MSBuild"));

        var found = Found.Single(diagnostics, id);
        Assert.Equal(ProjectFile, found.Location.GetLineSpan().Path);
        Assert.Equal(4, Found.Line(found));
    }

    [Theory]
    [InlineData("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>")]
    [InlineData("<WarningsNotAsErrors>$(WarningsNotAsErrors)</WarningsNotAsErrors>")]
    [InlineData("<AnalysisLevel>latest-all</AnalysisLevel>")]
    [InlineData("<AnalysisModeSecurity>All</AnalysisModeSecurity>")]
    [InlineData("<Nullable>enable</Nullable>")]
    [InlineData("<!-- <TreatWarningsAsErrors>false</TreatWarningsAsErrors> -->")]
    public async Task SettingsAtOrAboveTheFloorInAServiceFileBuild(string element) =>
        Assert.Empty(await Analyze(new HouseProject().AdditionalFile(ProjectFile, Project(element), "MSBuild")));

    [Theory]
    [InlineData("<AnalysisLevel>latest</AnalysisLevel><AnalysisMode>All</AnalysisMode>")]
    [InlineData("<AnalysisMode>Recommended</AnalysisMode><AnalysisLevel>latest</AnalysisLevel>")]
    [InlineData("<AnalysisLevelSecurity>latest</AnalysisLevelSecurity><AnalysisModeSecurity>All</AnalysisModeSecurity>")]
    public async Task ALevelInAServiceFileIsReadWithItsModeBesideIt(string elements) =>
        Assert.Empty(await Analyze(new HouseProject().AdditionalFile(ProjectFile, Project(elements), "MSBuild")));

    [Fact]
    public async Task ALevelInOneFileIsReadWithTheModeAnotherSets() =>
        Assert.Empty(await Analyze(new HouseProject()
            .Setting("AnalysisLevel", "latest")
            .Setting("AnalysisMode", "All")
            .AdditionalFile(ProjectFile, Project("<AnalysisLevel>latest</AnalysisLevel>"), "MSBuild")));

    [Theory]
    [InlineData("<AnalysisLevel>latest</AnalysisLevel><AnalysisModeSecurity>All</AnalysisModeSecurity>")]
    [InlineData("<AnalysisLevel>latest-minimum</AnalysisLevel><AnalysisMode>All</AnalysisMode>")]
    public async Task AModeThatDoesNotReachTheLevelLeavesItLowered(string elements)
    {
        var diagnostics = await Analyze(new HouseProject().AdditionalFile(ProjectFile, Project(elements), "MSBuild"));

        Assert.Contains("AnalysisLevel '", Found.Single(diagnostics, "BDE0017").GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASettingFoundInAFileIsNotReportedTwice()
    {
        var project = new HouseProject()
            .Setting("TreatWarningsAsErrors", "false")
            .AdditionalFile(ProjectFile, Project("<TreatWarningsAsErrors>false</TreatWarningsAsErrors>"), "MSBuild");

        var found = Found.Single(await Analyze(project), "BDE0015");

        Assert.True(found.Location.IsInSource || found.Location.Kind == LocationKind.ExternalFile);
    }

    [Fact]
    public async Task WithoutTheHouseBuildFilesTheEvaluatedSettingsAreNotRead() =>
        Assert.Empty(await Analyze(new HouseProject().Setting("TreatWarningsAsErrors", "false").WithoutHouseBuildFiles()));

    private static string Project(string element) => $"""
        <Project Sdk="Microsoft.NET.Sdk.Web">

          <PropertyGroup>
            {element}
          </PropertyGroup>

        </Project>
        """;

    private static Task<ImmutableArray<Diagnostic>> Analyze(HouseProject project) =>
        project.Source("Clock.cs", Clock).AnalyzeAsync(new RuleSetSettingsAnalyzer(), TestContext.Current.CancellationToken);
}
