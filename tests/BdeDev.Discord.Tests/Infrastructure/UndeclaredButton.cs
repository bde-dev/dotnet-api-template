using NetCord.Services.ComponentInteractions;

namespace BdeDev.Discord.Tests.Infrastructure;

public sealed class UndeclaredButton : ComponentInteractionModule<ButtonInteractionContext>
{
    public const string CustomId = "undeclared";
    public const string Reply = "an undeclared module ran";

    [ComponentInteraction(CustomId)]
    public static string Run() => Reply;
}
