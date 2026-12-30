using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using NetCord.Rest;

namespace BdeDev.Discord.Tests;

public sealed class AcknowledgementTests
{
    private const string DurationTag = "discord.interaction.acknowledgement.duration";
    private const string LateTag = "discord.interaction.acknowledgement.late";

    [Theory]
    [InlineData(InteractionKind.Button, 1.5, "false")]
    [InlineData(InteractionKind.Button, 3, "false")]
    [InlineData(InteractionKind.Button, 3.5, "true")]
    [InlineData(InteractionKind.SlashCommand, 3.5, "true")]
    public async Task TheTimeToTheFirstAnswerIsOnTheSpanAndALateOneIsFlagged(InteractionKind kind, double seconds, string late)
    {
        var clock = new ManualClock();
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            async interaction =>
            {
                clock.Advance(TimeSpan.FromSeconds(seconds));
                await interaction.SendResponseAsync(InteractionCallback.Message("done"));
            },
            services: services => services.AddSingleton<TimeProvider>(clock));

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, kind));

        Assert.Equal(seconds, double.Parse(root.Attributes[DurationTag], CultureInfo.InvariantCulture));
        Assert.Equal(late, root.Attributes[LateTag]);
    }

    [Fact]
    public async Task WorkAfterADeferredAnswerDoesNotCount()
    {
        var clock = new ManualClock();
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            async interaction =>
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                await interaction.SendResponseAsync(InteractionCallback.DeferredMessage());
                clock.Advance(TimeSpan.FromSeconds(60));
                await interaction.SendFollowupMessageAsync("done");
            },
            services: services => services.AddSingleton<TimeProvider>(clock));

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        Assert.Equal("1", root.Attributes[DurationTag]);
        Assert.Equal("false", root.Attributes[LateTag]);
    }

    [Fact]
    public async Task ALateAnswerDiscordRefusesIsFlaggedWithNoTimeToReport()
    {
        var clock = new ManualClock();
        using var discord = new FakeDiscord();
        discord.RefuseReplies(HttpStatusCode.NotFound);
        await using var host = await InteractionScenario.StartAsync(
            discord,
            async interaction =>
            {
                clock.Advance(TimeSpan.FromSeconds(4));
                await interaction.SendResponseAsync(InteractionCallback.Message("done"));
            },
            services: services => services.AddSingleton<TimeProvider>(clock));

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        Assert.Equal("true", root.Attributes[LateTag]);
        Assert.False(root.Attributes.ContainsKey(DurationTag));
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public void Advance(TimeSpan time) => Interlocked.Add(ref _ticks, time.Ticks);
    }
}
