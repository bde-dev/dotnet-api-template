using NetCord;
using NetCord.Rest;

namespace DiscordBotTemplate.Features.Ping;

public static class PingMessage
{
    public static string Text(int count) => count == 1 ? "Pong." : $"Pong, {count} times.";

    public static IEnumerable<IMessageComponentProperties> Buttons(int count) =>
        [new ActionRowProperties([new ButtonProperties($"{PingButton.Id}:{count}", "Again", ButtonStyle.Primary)])];
}
