using Microsoft.Extensions.Logging;
using NetCord.Gateway;
using NetCord.Hosting.Services;
using NetCord.Hosting.Services.ComponentInteractions;
using NetCord.Services;
using NetCord.Services.ComponentInteractions;

namespace BdeDev.Discord.Interactions;

internal sealed class ComponentHandling<TContext>(InteractionTracing tracing, char customIdSeparator)
    : IComponentInteractionPreExecutionHandler<TContext>,
      IComponentInteractionResultHandler<TContext>
    where TContext : IComponentInteractionContext
{
    public ValueTask<PreExecutionResult> HandleAsync(TContext context, GatewayClient? client, ILogger logger, IServiceProvider services)
    {
        tracing.Open(context.Interaction, customIdSeparator);
        return new(PreExecutionResult.Continue);
    }

    public ValueTask HandleResultAsync(IExecutionResult result, TContext context, GatewayClient? client, ILogger logger, IServiceProvider services) =>
        tracing.CloseAsync(context.Interaction, result);
}
