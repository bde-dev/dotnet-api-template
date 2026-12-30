using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetCord.Gateway;
using NetCord.Hosting.Gateway;
using NetCord.Logging;
using NetCord.Rest;

namespace BdeDev.Discord.Tests;

public sealed class IdsOnlyTests
{
    private const string Typed = "Seeded typed answer & more";
    private const string LeftOut = "[message left out: allow this exception type with AllowExceptionMessages<TException>() in AddDiscordBot to record it]";

    private static readonly string[] _personal =
    [
        FakeDiscord.UserName,
        FakeDiscord.DisplayName,
        FakeDiscord.Nickname,
        FakeDiscord.ChannelName,
        FakeDiscord.PickedUserName,
        FakeDiscord.PickedDisplayName,
        FakeDiscord.PickedNickname,
        FakeDiscord.PickedRoleName,
        FakeDiscord.PickedChannelName,
        FakeDiscord.MessageText,
        InteractionScenario.OptionValue,
        InteractionScenario.CustomIdArgument,
        InteractionScenario.SelectedValue,
        InteractionScenario.ModalInput,
        Typed,
    ];

    public enum Failure
    {
        Direct,
        Cause,
        Aggregate,
    }

    [Theory]
    [MemberData(nameof(InteractionScenario.EveryKind), MemberType = typeof(InteractionScenario))]
    public async Task AHandledInteractionLeavesNothingPersonalInAnySignal(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            interaction => interaction.SendResponseAsync(InteractionCallback.Message("done")),
            logLevel: "Trace");

        await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, kind));

        AssertNothingPersonal(host);
    }

    [Theory]
    [MemberData(nameof(InteractionScenario.EveryKind), MemberType = typeof(InteractionScenario))]
    public async Task AnExceptionThatQuotesThePersonIsRecordedWithoutItsMessage(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            _ => throw new InvalidOperationException(string.Join(' ', _personal), new FormatException(string.Join(' ', _personal))),
            logLevel: "Trace");

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, kind));

        AssertRecordedWithoutMessages(host, root, "System.InvalidOperationException", "System.FormatException");
    }

    [Theory]
    [InlineData(Failure.Direct, "System.InvalidOperationException")]
    [InlineData(Failure.Cause, "System.InvalidOperationException", "System.FormatException", "System.NotSupportedException")]
    [InlineData(Failure.Aggregate, "System.AggregateException", "System.FormatException", "System.TimeoutException", "System.NotSupportedException")]
    public async Task TypedTextAHandlerEncodedStaysOut(Failure failure, params string[] types)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => throw Quoting(failure), logLevel: "Trace");

        var sent = await discord.ModalAsync(InteractionScenario.NameOf(InteractionKind.Modal), new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = Typed });
        var root = await InteractionScenario.FinishAsync(host, sent);

        AssertRecordedWithoutMessages(host, root, types);
    }

    [Fact]
    public async Task AnExceptionThatWritesItsOwnStackTraceOrTextIsRecordedByItsFramesAlone()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => throw new TalkativeException(), logLevel: "Trace");

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        AssertRecordedWithoutMessages(host, root, typeof(TalkativeException).ToString());
        Assert.Contains(nameof(AnExceptionThatWritesItsOwnStackTraceOrTextIsRecordedByItsFramesAlone), StackTraceOf(root), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExceptionNetCordLogsAboutARequestIsRecordedWithoutItsMessage()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, _ => Task.CompletedTask);
        var logger = host.Services.GetRequiredService<IOptions<GatewayClientOptions>>().Value.RestClientConfiguration!.Logger!;

        logger.Log(LogLevel.Warning, "A request was cut off", new HttpRequestException(Encoded()), (state, exception) => $"{state} {exception?.Message}");
        await host.StopAndFlushAsync();

        var line = Assert.Single(host.Telemetry.Logs, log => log.Body.Contains("A request was cut off", StringComparison.Ordinal));
        Assert.Equal("System.Net.Http.HttpRequestException", line.Attributes["exception.type"]);
        Assert.Equal(LeftOut, line.Attributes["exception.message"]);
        AssertNothingPersonal(host);
    }

    [Fact]
    public async Task AnEventHandlerTheAppAddsToTheGatewayItselfIsRecordedWithoutItsMessage()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(discord, interaction => interaction.SendResponseAsync(InteractionCallback.Message("done")));
        host.Services.GetRequiredService<GatewayClient>().InteractionCreate += _ => throw new InvalidOperationException(Encoded(), new FormatException(Typed));

        await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        var line = Assert.Single(ErrorLines.OfTheBot(host.Telemetry));
        Assert.Equal("NetCord.Gateway.GatewayClient", line.Category);
        Assert.Contains("invoking an event handler", line.Body, StringComparison.Ordinal);
        Assert.Equal("System.InvalidOperationException", line.Attributes["exception.type"]);
        Assert.Equal(LeftOut, line.Attributes["exception.message"]);
        Assert.Contains($" ---> System.FormatException: {LeftOut}", line.Attributes["exception.stacktrace"], StringComparison.Ordinal);
        AssertNothingPersonal(host);
    }

    [Fact]
    public async Task AnAllowedExceptionWhoseMessageThrowsReadsAsLeftOutAndIsAnswered()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            _ => throw new BrokenMessageException(),
            logLevel: "Trace",
            alsoDeclare: bot => bot.AllowExceptionMessages<BrokenMessageException>());

        var sent = await InteractionScenario.SendAsync(discord, InteractionKind.Button);
        var root = await InteractionScenario.FinishAsync(host, sent);

        AssertRecordedWithoutMessages(host, root, typeof(BrokenMessageException).ToString());
        Assert.Contains(root.TraceId, Assert.Single(discord.RepliesTo(sent)).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(InteractionKind.Button)]
    [InlineData(InteractionKind.SlashCommand)]
    public async Task AFailureThatCannotBeRecordedIsStillAnsweredAndSaysSoWithoutAMessage(InteractionKind kind)
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            _ => throw new InvalidOperationException(Typed),
            logLevel: "Trace",
            services: services => LoggingThatFailsOnce.Add(services, "BdeDev.Discord.Interactions.InteractionTracing", Typed));

        var sent = await InteractionScenario.SendAsync(discord, kind);
        var root = await InteractionScenario.FinishAsync(host, sent);

        Assert.Contains(root.TraceId, Assert.Single(discord.RepliesTo(sent)).Text, StringComparison.Ordinal);
        var line = Assert.Single(ErrorLines.OfTheBot(host.Telemetry));
        Assert.Contains("could not be recorded", line.Body, StringComparison.Ordinal);
        Assert.Equal(root.TraceId, line.TraceId);
        AssertNothingPersonal(host);
    }

    [Fact]
    public async Task AnAllowedTypeIsRecordedWithItsMessageAndItsCauseIsJudgedByItsOwnType()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            _ => throw new InvalidOperationException("the shelf is empty", new FormatException(Typed)),
            logLevel: "Trace",
            alsoDeclare: bot => bot.AllowExceptionMessages<InvalidOperationException>());

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        Assert.Equal("the shelf is empty", Assert.Single(root.Events).Attributes["exception.message"]);
        Assert.StartsWith("System.InvalidOperationException: the shelf is empty", StackTraceOf(root), StringComparison.Ordinal);
        Assert.Contains($" ---> System.FormatException: {LeftOut}", StackTraceOf(root), StringComparison.Ordinal);
        AssertNothingPersonal(host);
    }

    [Fact]
    public async Task AnAllowedCauseIsRecordedWithItsMessageUnderAnExceptionThatIsNot()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            _ => throw new InvalidOperationException(Typed, new FormatException("the shelf is empty")),
            logLevel: "Trace",
            alsoDeclare: bot => bot.AllowExceptionMessages<FormatException>());

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        Assert.Equal(LeftOut, Assert.Single(root.Events).Attributes["exception.message"]);
        Assert.Contains(" ---> System.FormatException: the shelf is empty", StackTraceOf(root), StringComparison.Ordinal);
        AssertNothingPersonal(host);
    }

    [Fact]
    public async Task AllowingATypeDoesNotAllowTheTypesDerivedFromIt()
    {
        using var discord = new FakeDiscord();
        await using var host = await InteractionScenario.StartAsync(
            discord,
            _ => throw new FileNotFoundException(Typed),
            logLevel: "Trace",
            alsoDeclare: bot => bot.AllowExceptionMessages<Exception>().AllowExceptionMessages<IOException>());

        var root = await InteractionScenario.FinishAsync(host, await InteractionScenario.SendAsync(discord, InteractionKind.Button));

        AssertRecordedWithoutMessages(host, root, "System.IO.FileNotFoundException");
    }

    [Fact]
    public void AnAggregateCannotBeAllowedBecauseItsMessageRepeatsItsCauses()
    {
        var bot = new DiscordBotModules();

        Assert.Contains("allow the types of its causes", Assert.Throws<ArgumentException>(bot.AllowExceptionMessages<AggregateException>).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(bot.AllowExceptionMessages<DerivedAggregateException>);
    }

    private static Exception Quoting(Failure failure) => failure switch
    {
        Failure.Direct => new InvalidOperationException(Encoded()),
        Failure.Cause => new InvalidOperationException(Encoded(), new FormatException(Encoded(), new NotSupportedException(Encoded()))),
        Failure.Aggregate => new AggregateException(Encoded(), new FormatException(Encoded()), new TimeoutException(Encoded(), new NotSupportedException(Encoded()))),
        _ => throw new UnreachableException(),
    };

    private static string Encoded() => $"GET /search?q={UrlEncoded(Typed)} with {Base64(Typed)}";

    private static string UrlEncoded(string text) => Uri.EscapeDataString(text);

    private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    private static string StackTraceOf(OtlpPayload.Span root) => Assert.Single(root.Events).Attributes["exception.stacktrace"];

    private static void AssertRecordedWithoutMessages(DiscordHost host, OtlpPayload.Span root, params string[] types)
    {
        var recorded = Assert.Single(root.Events).Attributes;
        Assert.Equal(types[0], recorded["exception.type"]);
        Assert.Equal(types[0], root.StatusMessage);
        Assert.Equal(LeftOut, recorded["exception.message"]);
        Assert.All(types, type => Assert.Contains($"{type}: {LeftOut}", recorded["exception.stacktrace"], StringComparison.Ordinal));
        AssertNothingPersonal(host);
    }

    private static void AssertNothingPersonal(DiscordHost host)
    {
        var signals = TelemetryText.Of(host);
        Assert.NotEmpty(host.Telemetry.Logs);
        Assert.NotEmpty(host.Telemetry.MetricPoints);
        foreach (var text in _personal.SelectMany(text => new[] { text, UrlEncoded(text), Base64(text) }))
        {
            Assert.DoesNotContain(signals, signal => signal.Contains(text, StringComparison.OrdinalIgnoreCase));
        }
    }

    private sealed class TalkativeException : Exception
    {
        public override string Message => Typed;

        public override string StackTrace => Typed;

        public override string ToString() => Typed;
    }

    private sealed class BrokenMessageException : Exception
    {
        public override string Message => throw new InvalidOperationException(Typed);
    }

    private sealed class DerivedAggregateException : AggregateException;
}
