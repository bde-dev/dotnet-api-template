using System.Net;
using BdeDev.Testing.Discord;

namespace DiscordBotTemplate.Tests.Infrastructure;

public sealed class HealthTests
{
    private static readonly Uri _live = new("/health/live", UriKind.Relative);
    private static readonly Uri _ready = new("/health/ready", UriKind.Relative);
    private static readonly TimeSpan _betweenLooks = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task ABotIsReadyWhileItHoldsASessionAndLiveWithoutOne()
    {
        await using var bot = new BotFixture();
        await bot.InitializeAsync();
        using var client = bot.CreateClient();
        await AssertBecomesAsync(client, HttpStatusCode.OK);

        bot.Discord.GatewayUnreachable = true;
        bot.Discord.DropGateway();

        await AssertBecomesAsync(client, HttpStatusCode.ServiceUnavailable);
        using var live = await client.GetAsync(_live, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    private static async Task AssertBecomesAsync(HttpClient client, HttpStatusCode expected)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        patience.CancelAfter(FakeDiscord.Patience);
        while (await ReadinessAsync(client, patience.Token) != expected)
        {
            await Task.Delay(_betweenLooks, patience.Token);
        }
    }

    private static async Task<HttpStatusCode> ReadinessAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(_ready, cancellationToken);
        return response.StatusCode;
    }
}
