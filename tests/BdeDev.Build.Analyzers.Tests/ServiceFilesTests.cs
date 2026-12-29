using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace BdeDev.Build.Analyzers.Tests;

public sealed class ServiceFilesTests
{
    private const string Suppressed = "<Project><PropertyGroup><NoWarn>CA1822</NoWarn></PropertyGroup></Project>";

    [Theory]
    [InlineData("../../eng/Shared.props")]
    [InlineData("..\\..\\eng\\Shared.props")]
    [InlineData("$(MSBuildThisFileDirectory)../../eng/Shared.props")]
    [InlineData("$(RepositoryRoot)eng/Shared.props")]
    [InlineData("$(EngineeringFolder)/Shared.props")]
    [InlineData("$(RepositoryRoot)../service/eng/Shared.props")]
    [InlineData("/service/eng/Shared.props")]
    [InlineData("../../eng/*.props")]
    [InlineData("../../**/Shared.props")]
    public async Task ANestedFileAnImportReachesIsRead(string import)
    {
        var diagnostics = await Analyze(Service(import).AdditionalFile("/service/eng/Shared.props", Suppressed, "NestedMSBuild"));

        Assert.Equal("/service/eng/Shared.props", Found.Single(diagnostics, "BDE0004").Location.GetLineSpan().Path);
    }

    [Theory]
    [InlineData("../../other/Shared.props")]
    [InlineData("../../eng/Other.props")]
    [InlineData("$([MSBuild]::GetPathOfFileAbove('Shared.props', '$(MSBuildThisFileDirectory)../'))")]
    [InlineData("")]
    public async Task ANestedFileNoImportReachesIsNotRead(string import) =>
        Assert.Empty(await Analyze(Service(import).AdditionalFile("/service/eng/Shared.props", Suppressed, "NestedMSBuild")));

    [Fact]
    public async Task ANestedFileImportedByAnImportedNestedFileIsRead()
    {
        var project = Service("../../eng/First.props")
            .AdditionalFile("/service/eng/First.props", "<Project><Import Project=\"deeper/Second.props\" /></Project>", "NestedMSBuild")
            .AdditionalFile("/service/eng/deeper/Second.props", "<Project><Import Project=\"../First.props\" /><PropertyGroup><nowarn>CA1822</nowarn></PropertyGroup></Project>", "NestedMSBuild");

        Assert.EndsWith("Second.props", Found.Single(await Analyze(project), "BDE0004").Location.GetLineSpan().Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWorktreesCopyOfAFileTheServiceImportsFromItselfIsNotRead()
    {
        var project = Service("$(RepositoryRoot)eng/Shared.props")
            .AdditionalFile("/service/eng/Shared.props", "<Project />", "MSBuild")
            .AdditionalFile("/service/.worktrees/other/eng/Shared.props", Suppressed, "NestedMSBuild");

        Assert.Empty(await Analyze(project));
    }

    [Fact]
    public async Task ASettingInAnImportedNestedFileIsReadToo()
    {
        var project = Service("../../eng/Shared.props")
            .AdditionalFile("/service/eng/Shared.props", "<Project><PropertyGroup><NuGetAudit>false</NuGetAudit></PropertyGroup></Project>", "NestedMSBuild");

        var diagnostics = await project.AnalyzeAsync(new RuleSetSettingsAnalyzer(), TestContext.Current.CancellationToken);

        Assert.Equal("/service/eng/Shared.props", Found.Single(diagnostics, "BDE0023").Location.GetLineSpan().Path);
    }

    private static HouseProject Service(string import) =>
        new HouseProject()
            .Source("Clock.cs", "namespace Plain.Demo.Api;\n\npublic sealed class Clock { }\n")
            .AdditionalFile("/service/src/Api/Api.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"{import}\" /></Project>", "MSBuild");

    private static Task<ImmutableArray<Diagnostic>> Analyze(HouseProject project) =>
        project.AnalyzeAsync(new ConfigSuppressionAnalyzer(), TestContext.Current.CancellationToken);
}
