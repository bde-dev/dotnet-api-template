namespace DiscordBotTemplate.Tests.Features.Ping;

[Collection(BotHost.Name)]
public sealed class PingTests(BotFixture bot)
{
    [Fact]
    public async Task TheCommandAnswersWithAButton()
    {
        var pong = await bot.Discord.AnswerToAsync(await bot.Discord.SlashCommandAsync("ping"));

        Assert.StartsWith("Pong.", pong.Text, StringComparison.Ordinal);
        Assert.Equal("Again", Assert.Single(pong.Components).Label);
    }

    [Fact]
    public async Task EachPressOfTheButtonCountsOneMore()
    {
        var first = await bot.Discord.AnswerToAsync(await bot.Discord.SlashCommandAsync("ping"));
        var second = await bot.Discord.AnswerToAsync(await bot.Discord.ButtonAsync(Assert.Single(first.Components).CustomId));
        var third = await bot.Discord.AnswerToAsync(await bot.Discord.ButtonAsync(Assert.Single(second.Components).CustomId));

        Assert.StartsWith("Pong, 2 times.", second.Text, StringComparison.Ordinal);
        Assert.StartsWith("Pong, 3 times.", third.Text, StringComparison.Ordinal);
    }
}
