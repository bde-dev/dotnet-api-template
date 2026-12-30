namespace BdeDev.Templates.Tests;

[Collection(TemplateExecutionTestCollectionDefinition.Name)]
public sealed class DiscordBotExecutionTests : IClassFixture<DiscordBotExecutionFixture>, IDisposable
{
    private const string ComposeTokenVariable = "DISCORD_TOKEN";
    private const string ComposeGuildVariable = "DISCORD_GUILD_ID";
    private const string MalformedTokenThatIsNeverSentToDiscord = "not-a-token";
    private const string AnyGuild = "123456789012345678";

    private readonly DiscordBotExecutionFixture _fixture;
    private bool _disposed;

    public DiscordBotExecutionTests(DiscordBotExecutionFixture fixture, ITestOutputHelper outputHelper)
    {
        _fixture = fixture;
        _fixture.SetCurrentTestOutputHelper(outputHelper);
    }

    public static TheoryData<string[]> GetSupportedProjectConfigurations() =>
        [.. TemplateTestUtilities.GetPossibleOptions(TemplateTestUtilities.ChoiceSymbols(StampedTemplate.DiscordBot))];

    [Theory]
    [MemberData(nameof(GetSupportedProjectConfigurations))]
    public async Task EverySupportedCombinationRestoresAndBuildsCleanFromThisPack(string[] args)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var project = await _fixture.CreateProjectAsync(TemplateTestUtilities.GetProjectNameForArgs(args, "DiscordBot"), args, cancellationToken);
        await _fixture.AssertRunsOnTheTestHostSdkAsync(project, cancellationToken);
        await _fixture.CheckAgentFilesAsync(project, cancellationToken);
        TemplateExecutionFixture.AssertOwnVersionsAreThisPacks(project);
        await _fixture.RestoreProjectAsync(project, cancellationToken);
        _fixture.AssertRestoredFromThisPack();
        await _fixture.BuildProjectAsync(project, cancellationToken);
        await _fixture.AssertStampUntouchedAsync(project, cancellationToken);
    }

    [Fact]
    public async Task ABotStampStartsOnTheVariablesItsOwnComposeFilePasses()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var project = await CreateRestoredAndBuiltStamp("ComposeStart", cancellationToken);

        var start = await _fixture.StartOnComposeEnvironmentAsync(
            project,
            [(ComposeTokenVariable, MalformedTokenThatIsNeverSentToDiscord), (ComposeGuildVariable, AnyGuild)],
            cancellationToken);

        Assert.True(
            start.Listening,
            $"The stamp exited before answering its liveness check on the environment its own compose.yaml passes.\n\n{start.ExitOutput}");
        await _fixture.AssertStampUntouchedAsync(project, cancellationToken);
    }

    [Fact]
    public async Task ABotStampOutsideDevelopmentStopsAtBootNamingAnyRequiredSettingThatIsMissing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var onTheMachineAlready = new InheritedVariable("DOTNET_Discord__Token", MalformedTokenThatIsNeverSentToDiscord);
        var project = await CreateRestoredAndBuiltStamp("RequiredSettings", cancellationToken);

        var complete = await _fixture.StartOutsideDevelopmentAsync(
            project,
            [.. RequiredSettings.DiscordBot.Select(setting => (setting.Variable, setting.Value))],
            cancellationToken);

        Assert.True(complete.Listening, $"The stamp needs a setting that {nameof(RequiredSettings)} does not hold.\n\n{complete.ExitOutput}");
        await _fixture.AssertEachMissingSettingStopsTheBootAsync(project, RequiredSettings.DiscordBot, cancellationToken);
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

    private async Task<Project> CreateRestoredAndBuiltStamp(string projectName, CancellationToken cancellationToken)
    {
        var project = await _fixture.CreateProjectAsync(projectName, [], cancellationToken);
        await _fixture.RestoreProjectAsync(project, cancellationToken);
        await _fixture.BuildProjectAsync(project, cancellationToken);
        return project;
    }
}
