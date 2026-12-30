using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace DiscordBotTemplate.Features.Ping;

public sealed class PingCommand : ApplicationCommandModule<ApplicationCommandContext>
{
    [SlashCommand("ping", "Answers pong, with a button that asks again.")]
    public static InteractionMessageProperties Ping() => new()
    {
        Content = PingMessage.Text(count: 1),
        Components = PingMessage.Buttons(count: 1),
    };
}
