using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace BdeDev.Discord.Tests.Bot;

public sealed class FailingCommand : ApplicationCommandModule<ApplicationCommandContext>
{
    public const string Name = "fail";

    [SlashCommand(Name, "Defers, then fails.")]
    public async Task RunAsync()
    {
        await RespondAsync(InteractionCallback.DeferredMessage());
        throw new InvalidOperationException("the shelf is empty");
    }
}
