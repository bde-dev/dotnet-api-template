using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NetCord.Rest;

namespace BdeDev.Discord.Tests;

public sealed class ShutdownTests
{
    private const int WarningSeverity = 13;

    private static readonly TimeSpan _longEnoughToStopWithoutWaiting = TimeSpan.FromSeconds(2);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHandlerRunningWhenTheHostStopsIsStillAnsweredAndTraced(bool fails)
    {
        using var discord = new FakeDiscord();
        var handler = new HeldHandler();
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await handler.HoldAsync();
            if (fails)
            {
                throw new InvalidOperationException("the shelf is empty");
            }

            await interaction.SendResponseAsync(InteractionCallback.Message("done"));
        });
        var sent = await InteractionScenario.SendAsync(discord, InteractionKind.Button);
        await handler.Running;

        var stopping = host.StopAndFlushAsync();
        await Task.WhenAny(stopping, Task.Delay(_longEnoughToStopWithoutWaiting, TestContext.Current.CancellationToken));
        var stoppedEarly = stopping.IsCompleted;
        handler.Release();
        await stopping;

        Assert.False(stoppedEarly, "The host stopped while a handler was still running.");
        Assert.Single(discord.RepliesTo(sent));
        var root = await InteractionScenario.FinishAsync(host, sent);
        Assert.Equal(fails, root.IsError);
        Assert.Contains(host.Telemetry.Spans, span => span.IsClient && string.Equals(span.ParentSpanId, root.SpanId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task NothingNewIsTakenWhileTheHostWaitsForAHandler()
    {
        using var discord = new FakeDiscord();
        var handler = new HeldHandler();
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            await handler.HoldAsync();
            await interaction.SendResponseAsync(InteractionCallback.Message("done"));
        });
        var running = await InteractionScenario.SendAsync(discord, InteractionKind.Button);
        await handler.Running;

        var stopping = host.StopAndFlushAsync();
        await Task.WhenAny(stopping, Task.Delay(_longEnoughToStopWithoutWaiting, TestContext.Current.CancellationToken));
        var late = await InteractionScenario.SendAsync(discord, InteractionKind.SlashCommand);
        handler.Release();
        await stopping;

        Assert.Single(discord.RepliesTo(running));
        Assert.Empty(discord.RepliesTo(late));
    }

    [Fact]
    public async Task AHandlerThatOutlastsTheShutdownIsLeftAndCountedInAWarning()
    {
        using var discord = new FakeDiscord();
        var handler = new HeldHandler();
        await using var host = await InteractionScenario.StartAsync(discord, _ => handler.HoldAsync());
        await InteractionScenario.SendAsync(discord, InteractionKind.Button);
        await handler.Running;
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        shutdown.CancelAfter(TimeSpan.FromMilliseconds(300));

        await host.Services.GetRequiredService<IHost>().StopAsync(shutdown.Token).WaitAsync(FakeDiscord.Patience, TestContext.Current.CancellationToken);

        Assert.True(
            await OtlpReceiver.WaitForAsync(() => host.Telemetry.Logs.Any(log => log.SeverityNumber == WarningSeverity && log.Body.Contains("still running", StringComparison.Ordinal)), FakeDiscord.Patience),
            "No warning said that a handler was left running.");
        handler.Release();
    }

    private sealed class HeldHandler
    {
        private readonly TaskCompletionSource _running = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Running => _running.Task.WaitAsync(FakeDiscord.Patience, TestContext.Current.CancellationToken);

        public Task HoldAsync()
        {
            _running.TrySetResult();
            return _release.Task;
        }

        public void Release() => _release.TrySetResult();
    }
}
