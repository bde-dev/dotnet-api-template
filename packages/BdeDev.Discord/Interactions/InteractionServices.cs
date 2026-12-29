using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCord;
using NetCord.Gateway;
using NetCord.Hosting.Gateway;
using NetCord.Hosting.Services.ApplicationCommands;
using NetCord.Hosting.Services.ComponentInteractions;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;
using OpenTelemetry.Trace;

namespace BdeDev.Discord.Interactions;

internal static class InteractionServices
{
    public static IServiceCollection AddInteractionHandling(this IServiceCollection services, AllowedExceptionMessages allowedMessages)
    {
        services.AddSingleton(allowedMessages);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(provider => new Redactor(provider.GetRequiredService<IOptions<GatewayClientOptions>>().Value.Token, allowedMessages));
        services.AddSingleton<OpenInteractions>();
        services.AddSingleton<InteractionTracing>();
        services.AddSingleton<ILogger<GatewayClient>, RedactingGatewayLogger>();
        services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddSource(InteractionTracing.SourceName));

        return services
            .ConfigureAfterTheApp<GatewayClientOptions>(KeepTokensOutOfRestTelemetry)
            .AddHandledCommands()
            .AddHandledComponents<ButtonInteraction, ButtonInteractionContext>()
            .AddHandledComponents<StringMenuInteraction, StringMenuInteractionContext>()
            .AddHandledComponents<UserMenuInteraction, UserMenuInteractionContext>()
            .AddHandledComponents<RoleMenuInteraction, RoleMenuInteractionContext>()
            .AddHandledComponents<MentionableMenuInteraction, MentionableMenuInteractionContext>()
            .AddHandledComponents<ChannelMenuInteraction, ChannelMenuInteractionContext>()
            .AddHandledComponents<ModalInteraction, ModalInteractionContext>();
    }

    private static void KeepTokensOutOfRestTelemetry(GatewayClientOptions options, IServiceProvider services)
    {
        var configured = options.RestClientConfiguration;
        var redactor = new Redactor(options.Token, services.GetRequiredService<AllowedExceptionMessages>());
        options.RestClientConfiguration = new RestClientConfiguration
        {
            Hostname = configured?.Hostname,
            Version = configured?.Version,
            DefaultRequestProperties = configured?.DefaultRequestProperties,
            RateLimitManager = configured?.RateLimitManager,
            RequestHandler = new DiscordRequestHandler(
                configured?.RequestHandler ?? new RestRequestHandler(),
                redactor,
                services.GetRequiredService<OpenInteractions>()),
            Logger = new RedactingRestLogger(services.GetRequiredService<ILogger<RestClient>>(), redactor),
        };
    }

    private static IServiceCollection AddHandledCommands(this IServiceCollection services) =>
        services.AddApplicationCommands<ApplicationCommandInteraction, ApplicationCommandContext, AutocompleteInteractionContext>()
            .ConfigureAfterTheApp<ApplicationCommandServiceOptions<ApplicationCommandInteraction, ApplicationCommandContext, AutocompleteInteractionContext>>((options, provider) =>
        {
            var handling = ActivatorUtilities.CreateInstance<CommandHandling>(provider);
            options.AutoRegisterCommands = false;
            options.PreExecutionHandler = handling;
            options.ResultHandler = handling;
            options.AutocompletePreExecutionHandler = handling;
            options.AutocompleteResultHandler = handling;
        });

    private static IServiceCollection AddHandledComponents<TInteraction, TContext>(this IServiceCollection services)
        where TInteraction : ComponentInteraction
        where TContext : IComponentInteractionContext =>
        services.AddComponentInteractions<TInteraction, TContext>()
            .ConfigureAfterTheApp<ComponentInteractionServiceOptions<TInteraction, TContext>>((options, provider) =>
        {
            var separator = options.ParameterSeparator ?? ComponentInteractionServiceConfiguration<TContext>.Default.ParameterSeparator;
            var handling = new ComponentHandling<TContext>(provider.GetRequiredService<InteractionTracing>(), separator);
            options.PreExecutionHandler = handling;
            options.ResultHandler = handling;
        });
}
