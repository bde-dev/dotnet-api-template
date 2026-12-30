using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BdeDev.Discord.Tests;

public sealed class AppUnderTestTests
{
    private const int DisposalsThatCatchTheRace = 40;

    [Fact]
    public async Task ABotsOwnProgramAnswersADeferredFailureWithAFollowUp()
    {
        using var discord = new FakeDiscord();
        await using var bot = new BotFixture(discord);
        await bot.InitializeAsync();

        var sent = await discord.SlashCommandAsync(FailingCommand.Name);
        var answer = await discord.AnswerToAsync(sent);

        Assert.Equal(sent.FollowUpPath, answer.Path);
        Assert.StartsWith("Something went wrong", answer.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DisposingTheFixtureNeverRacesTheAppsOwnShutdown()
    {
        for (var round = 0; round < DisposalsThatCatchTheRace; round++)
        {
            using var discord = new FakeDiscord();
            await using var bot = new BotFixture(discord);
            await bot.InitializeAsync();
            await discord.WaitUntilConnectedAsync();
        }
    }

    [Fact]
    public async Task AnAppThatNeverStopsFailsTheDisposalSayingSo()
    {
        using var discord = new FakeDiscord();
        var stuck = new StuckService();
        var bot = new BotFixture(discord, services => services.AddSingleton<IHostedService>(stuck), stopTimeout: TimeSpan.FromMilliseconds(300));
        await bot.InitializeAsync();

        var refusal = await Assert.ThrowsAsync<TimeoutException>(async () => await bot.DisposeAsync());

        Assert.Contains("did not stop within", refusal.Message, StringComparison.Ordinal);
        stuck.Release();
        await bot.DisposeAsync();
    }

    [Fact]
    public async Task DisposingTheFixtureDisposesTheAppsHost()
    {
        using var discord = new FakeDiscord();
        var bot = new WatchedFixture(discord);
        await bot.InitializeAsync();
        Assert.Equal(0, bot.HostDisposals);

        await bot.DisposeAsync();

        Assert.Equal(1, bot.HostDisposals);
    }

    private sealed class WatchedFixture(FakeDiscord discord) : ApiFixture<Program>
    {
        private int _hostDisposals;

        public int HostDisposals => Volatile.Read(ref _hostDisposals);

        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseDiscord(discord);

        protected override IHost CreateHost(IHostBuilder builder) =>
            base.CreateHost(new DisposalWatchingHostBuilder(builder, () => Interlocked.Increment(ref _hostDisposals)));
    }

    private sealed class BotFixture(FakeDiscord discord, Action<IServiceCollection>? services = null, TimeSpan? stopTimeout = null) : ApiFixture<Program>
    {
        protected override TimeSpan StopTimeout => stopTimeout ?? base.StopTimeout;

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseDiscord(discord).ConfigureServices(collection => services?.Invoke(collection));
    }

    private sealed class StuckService : IHostedService
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _released.SetResult();

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => _released.Task;
    }
}
