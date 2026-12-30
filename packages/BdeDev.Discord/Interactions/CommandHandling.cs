using Microsoft.Extensions.Logging;
using NetCord.Gateway;
using NetCord.Hosting.Services;
using NetCord.Hosting.Services.ApplicationCommands;
using NetCord.Services;
using NetCord.Services.ApplicationCommands;

namespace BdeDev.Discord.Interactions;

internal sealed class CommandHandling(InteractionTracing tracing)
    : IApplicationCommandPreExecutionHandler<ApplicationCommandContext>,
      IApplicationCommandResultHandler<ApplicationCommandContext>,
      IAutocompleteInteractionPreExecutionHandler<AutocompleteInteractionContext>,
      IAutocompleteInteractionResultHandler<AutocompleteInteractionContext>
{
    public ValueTask<PreExecutionResult> HandleAsync(ApplicationCommandContext context, GatewayClient? client, ILogger logger, IServiceProvider services)
    {
        tracing.Open(context.Interaction, customIdSeparator: null);
        return new(PreExecutionResult.Continue);
    }

    public ValueTask<PreExecutionResult> HandleAsync(AutocompleteInteractionContext context, GatewayClient? client, ILogger logger, IServiceProvider services)
    {
        tracing.Open(context.Interaction, customIdSeparator: null);
        return new(PreExecutionResult.Continue);
    }

    public ValueTask HandleResultAsync(IExecutionResult result, ApplicationCommandContext context, GatewayClient? client, ILogger logger, IServiceProvider services) =>
        tracing.CloseAsync(context.Interaction, result);

    public ValueTask HandleResultAsync(IExecutionResult result, AutocompleteInteractionContext context, GatewayClient? client, ILogger logger, IServiceProvider services) =>
        tracing.CloseAsync(context.Interaction, result);
}
