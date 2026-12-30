using System.Net;
using NetCord.Rest;

namespace BdeDev.Discord.Tests;

public sealed class InteractionFailureTests
{
    private const int LowestWarningSeverity = 13;
    private const int LowestErrorSeverity = 17;

    [Theory]
    [MemberData(nameof(InteractionScenario.EveryKind), MemberType = typeof(InteractionScenario))]
    public async Task AThrowingHandlerMarksItsRootSpanAndWritesOneErrorLineInThatTrace(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => throw new InvalidOperationException("the shelf is empty"));

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, kind));

        AssertRecorded(root);
        AssertOneErrorLine(host, root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefusedFailureReplyNeitherHidesTheFailureNorAddsAnErrorLine(bool acknowledgedFirst)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, async interaction =>
        {
            if (acknowledgedFirst)
            {
                await interaction.SendResponseAsync(InteractionCallback.DeferredMessage());
            }

            discord.RefuseReplies(HttpStatusCode.NotFound);
            discord.RefuseFollowUps(HttpStatusCode.NotFound);
            throw new InvalidOperationException("the shelf is empty");
        });

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        AssertRecorded(root);
        AssertOneErrorLine(host, root);
        var refusal = Assert.Single(host.Telemetry.Logs, log => log.SeverityNumber is >= LowestWarningSeverity and < LowestErrorSeverity && string.Equals(log.TraceId, root.TraceId, StringComparison.Ordinal));
        Assert.Contains("did not reach Discord", refusal.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnInteractionWithNoHandlerReadsAsFailedWithoutAnErrorLine()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => Task.CompletedTask);

        var root = await InteractionScenario.FinishAsync(host, await discord.ButtonAsync("nobody-handles-this"));

        Assert.True(root.IsError);
        Assert.DoesNotContain(host.Telemetry.Logs, log => log.SeverityNumber >= LowestErrorSeverity);
    }

    private static void AssertRecorded(OtlpPayload.Span root)
    {
        Assert.True(root.IsError);
        var recorded = Assert.Single(root.Events);
        Assert.Equal("exception", recorded.Name);
        Assert.Equal("System.InvalidOperationException", recorded.Attributes["exception.type"]);
        Assert.Contains("message left out", recorded.Attributes["exception.message"], StringComparison.Ordinal);
        Assert.Contains(nameof(InteractionFailureTests), recorded.Attributes["exception.stacktrace"], StringComparison.Ordinal);
    }

    private static void AssertOneErrorLine(DiscordHost host, OtlpPayload.Span root)
    {
        var line = Assert.Single(host.Telemetry.Logs, log => log.SeverityNumber >= LowestErrorSeverity);
        Assert.Equal(root.TraceId, line.TraceId);
        var recorded = Assert.Single(root.Events);
        foreach (var part in new[] { "exception.type", "exception.message", "exception.stacktrace" })
        {
            Assert.Equal(recorded.Attributes[part], line.Attributes[part]);
        }

        Assert.Contains(recorded.Attributes["exception.stacktrace"], line.Body, StringComparison.Ordinal);
    }
}
