using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NetCord.Hosting.Gateway;

namespace BdeDev.Discord;

/// <summary>A Discord bot on the gateway, so it needs no public endpoint.</summary>
public static class DiscordBotExtensions
{
    /// <summary>
    /// Registers a NetCord gateway bot that connects when the host starts and runs only the modules
    /// <paramref name="bot"/> declares. The host refuses to start without <c>Discord:Token</c>, or without
    /// <c>Discord:GuildId</c> while <c>Discord:Registration</c> is <c>Guild</c>, its value when unset, or when
    /// <c>Discord:Registration</c> is not one of <see cref="CommandRegistration"/>'s values.
    /// Call it once, after <c>ConfigureObservability</c>. NetCord's own <c>Configure</c> calls may come before or after it: a transport or
    /// connection the app sets is kept and wrapped, and the package alone decides registration, start and stop, and what answers a failure
    /// of a declared module. Interaction handlers the app adds to NetCord itself, for a context type of its own, are outside the
    /// package: they get no span, and NetCord answers their failures.
    /// </summary>
    /// <param name="builder">The application builder.</param>
    /// <param name="bot">Declares the app's command, button, select menu and modal modules, and the exception types whose messages may reach telemetry.</param>
    /// <exception cref="InvalidOperationException">The builder already has a bot.</exception>
    public static WebApplicationBuilder AddDiscordBot(this WebApplicationBuilder builder, Action<DiscordBotModules> bot)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(bot);
        if (builder.Services.Any(service => service.ServiceType == typeof(AllowedExceptionMessages)))
        {
            throw new InvalidOperationException($"{nameof(AddDiscordBot)} was called twice: declare every module of the bot in one call.");
        }

        var modules = new DiscordBotModules();
        bot(modules);

        builder.Services.AddOptionsWithValidateOnStart<DiscordBotOptions>()
            .Configure<IConfiguration>(DiscordBotSettings.ReadInto)
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.Token),
                $"{DiscordBotOptions.TokenKey} is not set: the bot cannot connect without its token. Set the environment variable {DiscordBotOptions.TokenKey.Replace(":", "__", StringComparison.Ordinal)}, and keep the token out of every file you commit.")
            .Validate(
                options => Enum.IsDefined(options.Registration),
                $"{DiscordBotOptions.RegistrationKey} is not a registration scope: use {nameof(CommandRegistration.Guild)}, {nameof(CommandRegistration.Global)} or {nameof(CommandRegistration.Off)}.")
            .Validate(
                options => options.GuildId is not DiscordBotSettings.UnreadableGuildId,
                $"{DiscordBotOptions.GuildIdKey} is not a server id: it is the number Discord gives as Copy Server ID, digits only.")
            .Validate(
                options => options.Registration is not CommandRegistration.Guild || options.GuildId is not null,
                $"{DiscordBotOptions.GuildIdKey} is not set: commands are registered in that guild unless {DiscordBotOptions.RegistrationKey} is {nameof(CommandRegistration.Global)} or {nameof(CommandRegistration.Off)}.");

        builder.Services.AddHostedService(services => new ModuleDeclaration(modules, services));
        builder.Services.AddDiscordGateway();
        builder.Services.AddInteractionHandling(modules.AllowedMessages);
        builder.Services.AddGatewayLifecycle();
        return builder;
    }
}
