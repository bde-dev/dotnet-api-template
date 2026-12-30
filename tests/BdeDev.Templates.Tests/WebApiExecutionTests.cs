using System.Text.RegularExpressions;

namespace BdeDev.Templates.Tests;

[Collection(TemplateExecutionTestCollectionDefinition.Name)]
public sealed partial class WebApiExecutionTests : IClassFixture<WebApiExecutionFixture>, IDisposable
{
    private const string ComposeAuthorityVariable = "AUTH_AUTHORITY";
    private const string ComposeAudienceVariable = "AUTH_AUDIENCE";
    private const string ComposeAuthority = "https://issuer.example";
    private const string PascalCaseConvention = "each dot-separated part of a project name is an upper-case letter followed by letters and digits only, as in MyApi, Acme.Orders or AcmeAPI.";

    private static readonly string[] _allSymbols = ["--database=postgres", "--auth=jwt", "--cache=valkey", "--messaging=wolverine", "--benchmarks"];

    private readonly WebApiExecutionFixture _fixture;
    private bool _disposed;

    public WebApiExecutionTests(WebApiExecutionFixture fixture, ITestOutputHelper outputHelper)
    {
        _fixture = fixture;
        _fixture.SetCurrentTestOutputHelper(outputHelper);
    }

    public static TheoryData<string[]> GetSupportedProjectConfigurations()
    {
        var configurations = new TheoryData<string[]>();

        foreach (var args in TemplateTestUtilities.GetPossibleOptions(TemplateTestUtilities.ChoiceSymbols(StampedTemplate.WebApi)))
        {
            if (!IsPruned(args))
            {
                configurations.Add(args);
            }
        }

        return configurations;
    }

    public static TheoryData<string[]> GetPrunedProjectConfigurations()
    {
        var configurations = new TheoryData<string[]>();

        foreach (var args in TemplateTestUtilities.GetPossibleOptions(TemplateTestUtilities.ChoiceSymbols(StampedTemplate.WebApi)))
        {
            if (IsPruned(args))
            {
                configurations.Add(args);
            }
        }

        return configurations;
    }

    [Theory]
    [MemberData(nameof(GetSupportedProjectConfigurations))]
    public async Task EverySupportedCombinationRestoresAndBuildsCleanFromThisPack(string[] args) =>
        await CreateRestoreAndBuild(TemplateTestUtilities.GetProjectNameForArgs(args, "WebApi"), args);

    [Theory]
    [MemberData(nameof(GetPrunedProjectConfigurations))]
    public async Task EveryPrunedCombinationStampsTheSameBytesAsTheOneItStandsFor(string[] args)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] provenArgs = [.. args.Select(arg => arg.StartsWith("--database=", StringComparison.Ordinal) ? "--database=postgres" : arg)];
        var name = TemplateTestUtilities.GetProjectNameForArgs(args, "Pruned");

        var pruned = await _fixture.StampForComparisonAsync(name, args, name, cancellationToken);
        var proven = await _fixture.StampForComparisonAsync(name, provenArgs, $"{name}.Proven", cancellationToken);

        StampedTree.AssertSame(proven.RootPath, pruned.RootPath);
    }

    [Fact]
    public async Task TheAllSymbolsStampWithBenchmarksRestoresAndBuildsCleanFromThisPack()
    {
        string[] args = ["--database=postgres", "--auth=jwt", "--cache=valkey", "--messaging=wolverine", "--benchmarks"];
        var project = await CreateRestoreAndBuild(TemplateTestUtilities.GetProjectNameForArgs(args, "WebApi"), args);
        await _fixture.AssertEveryBenchmarkRunsAsync(project, stampedBenchmarks: 2, TestContext.Current.CancellationToken);
    }

    [Theory]
    [Trait(FullLayer.Trait, FullLayer.Name)]
    [InlineData("my-api")]
    [InlineData("my api")]
    [InlineData("my_api")]
    [InlineData("myApi")]
    [InlineData("2faApi")]
    [InlineData("backend")]
    [InlineData("My-Api")]
    [InlineData("Acme.orders")]
    public async Task AStampNameThatIsNotPascalCaseIsRefusedOnceForEachProjectByTheFirstBuildBeforeAnyOtherError(string name)
    {
        FullLayer.SkipUnlessAskedFor();
        var cancellationToken = TestContext.Current.CancellationToken;
        var project = await _fixture.CreateProjectAsync(name, _allSymbols, cancellationToken);
        string[] stampedProjects =
        [
            .. Directory.EnumerateFiles(project.RootPath, "*.csproj", SearchOption.AllDirectories)
                .Select(Path.GetFileNameWithoutExtension)
                .OfType<string>()
                .Order(StringComparer.Ordinal),
        ];

        var build = await _fixture.FirstBuildAsync(project, cancellationToken);
        var output = build.StandardOutput + build.StandardError;
        string[] errors = [.. output.Split('\n').Where(line => ErrorLine().IsMatch(line)).Select(line => line.Trim()).Distinct(StringComparer.Ordinal)];

        Assert.True(build.ExitCode != 0, $"The first build of a stamp named '{name}' succeeded.\n\n{output}");
        Assert.True(errors.Length > 0, $"The first build of a stamp named '{name}' failed with no error line.\n\n{output}");
        string[] others = [.. errors.Where(error => !Refusal().IsMatch(error) || !error.Contains($"is not PascalCase: {PascalCaseConvention}", StringComparison.Ordinal))];
        Assert.True(others.Length == 0, $"The first build of a stamp named '{name}' failed on something other than the name, or without stating the convention:\n{string.Join('\n', others)}");

        var refusals = errors.Select(error => Refusal().Match(error))
            .Select(match => (Quoted: match.Groups["quoted"].Value, Project: Path.GetFileNameWithoutExtension(match.Groups["project"].Value)))
            .ToArray();
        string[] misquoted = [.. refusals.Where(refusal => !string.Equals(refusal.Quoted, refusal.Project, StringComparison.Ordinal)).Select(refusal => $"{refusal.Project} quoted as '{refusal.Quoted}'")];
        Assert.True(misquoted.Length == 0, string.Join('\n', misquoted));
        Assert.Equal(stampedProjects, refusals.Select(refusal => refusal.Project).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        await _fixture.AssertStampUntouchedAsync(project, cancellationToken);
    }

    [Theory]
    [Trait(FullLayer.Trait, FullLayer.Name)]
    [InlineData("MyApi")]
    [InlineData("Acme.Orders")]
    [InlineData("AcmeAPI")]
    [InlineData("Api2")]
    public async Task APascalCaseStampNameIsNeverRefused(string name)
    {
        FullLayer.SkipUnlessAskedFor();
        await CreateRestoreAndBuild(name, ["--database=none", "--auth=none", "--cache=none", "--messaging=none"]);
    }

    [Fact]
    [Trait(FullLayer.Trait, FullLayer.Name)]
    public async Task ADottedPascalCaseStampNameWithEverySymbolIsNotRefused()
    {
        FullLayer.SkipUnlessAskedFor();
        var cancellationToken = TestContext.Current.CancellationToken;
        var project = await _fixture.CreateProjectAsync("Acme.Orders", _allSymbols, "Acme.Orders.EverySymbol", cancellationToken);
        await _fixture.CheckAgentFilesAsync(project, cancellationToken);
        TemplateExecutionFixture.AssertOwnVersionsAreThisPacks(project);
        await _fixture.RestoreProjectAsync(project, cancellationToken);
        _fixture.AssertRestoredFromThisPack();
        await _fixture.BuildProjectAsync(project, cancellationToken);
        await _fixture.AssertStampUntouchedAsync(project, cancellationToken);
    }

    [Fact]
    public async Task TheDefaultStampPassesItsOwnFloorTests()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var project = await _fixture.CreateProjectAsync("FloorAlone", [], cancellationToken);
        await _fixture.RestoreProjectAsync(project, cancellationToken);
        await _fixture.BuildProjectAsync(project, cancellationToken);
        await _fixture.RunStampedTestsAsync(project, "FloorTests", cancellationToken);
        await _fixture.AssertStampUntouchedAsync(project, cancellationToken);
    }

    [Fact]
    public async Task AJwtStampStartsOnTheVariablesItsOwnComposeFilePasses()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var project = await CreateRestoredAndBuiltJwtStamp("ComposeStart", cancellationToken);

        var start = await _fixture.StartOnComposeEnvironmentAsync(
            project,
            [(ComposeAuthorityVariable, ComposeAuthority), (ComposeAudienceVariable, "stamp-api")],
            cancellationToken);

        Assert.True(
            start.Listening,
            $"The stamp exited before answering its liveness check on the environment its own compose.yaml passes.\n\n{start.ExitOutput}");
        await _fixture.AssertStampUntouchedAsync(project, cancellationToken);
    }

    [Fact]
    public async Task AJwtStampGivenNoAudienceRefusesToStartAndNamesTheSettingThatBinds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var project = await CreateRestoredAndBuiltJwtStamp("ComposeStartNoAudience", cancellationToken);

        var start = await _fixture.StartOnComposeEnvironmentAsync(
            project,
            [(ComposeAuthorityVariable, ComposeAuthority), (ComposeAudienceVariable, string.Empty)],
            cancellationToken);

        Assert.False(start.Listening, "The stamp answered its liveness check with no audience configured.");
        Assert.Matches(@"\bValidAudiences?\b", start.ExitOutput);
        Assert.DoesNotMatch(@"\bAudience\b", start.ExitOutput);
        await _fixture.AssertStampUntouchedAsync(project, cancellationToken);
    }

    [Fact]
    public async Task AStampOutsideDevelopmentStartsOnItsRequiredSettingsAloneAndStopsAtBootNamingAnyOneThatIsMissing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var onTheMachineAlready = new InheritedVariable("connectionstrings__cache", "127.0.0.1:1");
        var project = await CreateRestoredAndBuiltStamp("RequiredSettings", ["--database=postgres", "--auth=jwt", "--cache=valkey"], cancellationToken);

        var complete = await _fixture.StartOutsideDevelopmentAsync(
            project,
            [.. RequiredSettings.WebApiWithoutMessaging.Select(setting => (setting.Variable, setting.Value))],
            cancellationToken);

        Assert.True(complete.Listening, $"The stamp needs a setting that {nameof(RequiredSettings)} does not hold.\n\n{complete.ExitOutput}");
        await _fixture.AssertEachMissingSettingStopsTheBootAsync(project, RequiredSettings.WebApiWithoutMessaging, cancellationToken);
    }

    [Fact]
    public async Task AMessagingStampOutsideDevelopmentReachesForItsDatabaseOnItsRequiredSettingsAndStopsAtBootNamingAMissingOne()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var project = await CreateRestoredAndBuiltStamp("RequiredMessagingSettings", ["--database=postgres", "--messaging=wolverine"], cancellationToken);

        var complete = await _fixture.StartOutsideDevelopmentAsync(
            project,
            [.. RequiredSettings.Messaging.Select(setting => (setting.Variable, setting.Value))],
            cancellationToken);

        Assert.Contains($"Failed to connect to {RequiredSettings.UnreachableDatabase}", complete.ExitOutput, StringComparison.Ordinal);
        await _fixture.AssertEachMissingSettingStopsTheBootAsync(project, RequiredSettings.Messaging, cancellationToken);
    }

    [Theory]
    [Trait(FullLayer.Trait, FullLayer.Name)]
    [MemberData(nameof(GetSupportedProjectConfigurations))]
    public async Task EveryCombinationPassesItsOwnStampedCi(string[] args)
    {
        FullLayer.SkipUnlessAskedFor();
        var cancellationToken = TestContext.Current.CancellationToken;

        var project = await _fixture.CreateProjectAsync(TemplateTestUtilities.GetProjectNameForArgs(args, "StampedCi"), args, cancellationToken);
        await _fixture.ReplayStampedCiAsync(project, cancellationToken);
        await _fixture.AssertStampUntouchedAsync(project, cancellationToken);
    }

    [Fact]
    [Trait(FullLayer.Trait, FullLayer.Name)]
    public async Task EachSeededBreakTurnsTheDefaultStampsCiRed()
    {
        FullLayer.SkipUnlessAskedFor();
        var cancellationToken = TestContext.Current.CancellationToken;

        var project = await _fixture.CreateProjectAsync("SeededBreaks", [], cancellationToken);
        await _fixture.ProveSeededBreaksTurnStampedCiRedAsync(project, cancellationToken);
        await _fixture.AssertStampUntouchedAsync(project, cancellationToken);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _fixture.SetCurrentTestOutputHelper(outputHelper: null);
    }

    private static bool IsPruned(string[] args) =>
        TemplateTestUtilities.HasOption(args, "--messaging", "wolverine") && !TemplateTestUtilities.HasOption(args, "--database", "postgres");

    private Task<Project> CreateRestoredAndBuiltJwtStamp(string projectName, CancellationToken cancellationToken) =>
        CreateRestoredAndBuiltStamp(projectName, ["--auth=jwt"], cancellationToken);

    private async Task<Project> CreateRestoredAndBuiltStamp(string projectName, string[] args, CancellationToken cancellationToken)
    {
        var project = await _fixture.CreateProjectAsync(projectName, args, cancellationToken);
        await _fixture.RestoreProjectAsync(project, cancellationToken);
        await _fixture.BuildProjectAsync(project, cancellationToken);
        return project;
    }

    private async Task<Project> CreateRestoreAndBuild(string projectName, string[] args)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var project = await _fixture.CreateProjectAsync(projectName, args, cancellationToken);
        await _fixture.AssertRunsOnTheTestHostSdkAsync(project, cancellationToken);
        await _fixture.CheckAgentFilesAsync(project, cancellationToken);
        TemplateExecutionFixture.AssertOwnVersionsAreThisPacks(project);
        await _fixture.RestoreProjectAsync(project, cancellationToken);
        _fixture.AssertRestoredFromThisPack();
        await _fixture.BuildProjectAsync(project, cancellationToken);
        await _fixture.AssertStampUntouchedAsync(project, cancellationToken);
        return project;
    }

    [GeneratedRegex(@"(^|\s)error( [A-Za-z]+[0-9]+)?\s*:", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ErrorLine();

    [GeneratedRegex(@"\berror BDE0022: The project name '(?<quoted>.*)' is not PascalCase: .*\[(?<project>[^\]]+\.csproj)\]$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Refusal();
}
