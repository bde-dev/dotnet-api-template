namespace DiscordBotTemplate.Tests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class BotHost : ICollectionFixture<BotFixture>
{
    public const string Name = "Bot";
}
