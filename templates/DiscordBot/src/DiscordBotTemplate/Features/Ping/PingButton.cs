using NetCord.Rest;
using NetCord.Services.ComponentInteractions;

namespace DiscordBotTemplate.Features.Ping;

public sealed class PingButton : ComponentInteractionModule<ButtonInteractionContext>
{
    public const string Id = "ping-again";

    [ComponentInteraction(Id)]
    public static InteractionCallbackProperties Again(int count) => InteractionCallback.ModifyMessage(message =>
    {
        message.Content = PingMessage.Text(count + 1);
        message.Components = PingMessage.Buttons(count + 1);
    });
}
