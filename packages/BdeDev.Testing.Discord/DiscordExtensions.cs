using Microsoft.AspNetCore.Hosting;
using NetCord.Hosting.Gateway;

namespace BdeDev.Testing.Discord;

/// <summary>Points a bot under test at a <see cref="FakeDiscord"/>.</summary>
public static class DiscordExtensions
{
    /// <summary>
    /// Connects the bot to <paramref name="discord"/> in place of Discord, and sets <c>Discord:Token</c> and
    /// <c>Discord:GuildId</c> to the fake's own. Call from <c>ConfigureWebHost</c>.
    /// </summary>
    /// <param name="builder">The web host builder of the bot under test.</param>
    /// <param name="discord">The fake the bot connects to; it outlives the host.</param>
    public static IWebHostBuilder UseDiscord(this IWebHostBuilder builder, FakeDiscord discord)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(discord);
        return builder
            .UseSetting(DiscordBotOptions.TokenKey, FakeDiscord.BotToken)
            .UseSetting(DiscordBotOptions.GuildIdKey, InteractionPayload.Id(FakeDiscord.GuildId))
            .ConfigureServices(services => services.ConfigureDiscordGateway(discord.Impersonate));
    }
}
