using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCord.Gateway;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace BdeDev.Discord.Registration;

internal sealed partial class CommandRegistrar(
    IServiceProvider services,
    GatewayClient client,
    IOptions<DiscordBotOptions> options,
    TimeProvider clock,
    Redactor redactor,
    ILogger<CommandRegistrar> logger)
{
    private static readonly TimeSpan _giveUpAfter = TimeSpan.FromSeconds(30);

    public async Task<RegistrationOutcome> RegisterAsync(CancellationToken stoppingToken)
    {
        var scope = options.Value.Registration;
        if (scope is CommandRegistration.Off)
        {
            return RegistrationOutcome.Settled;
        }

        using var limit = new CancellationTokenSource(_giveUpAfter, clock);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, limit.Token);
        try
        {
            var registered = await OverwriteAsync(scope, deadline.Token);
            LogRegistered(logger, registered.Count, scope);
            return RegistrationOutcome.Settled;
        }
        catch (RestException refusal) when (refusal.StatusCode is HttpStatusCode.Unauthorized)
        {
            return RegistrationOutcome.TokenRejected;
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            new FailureAccount(exception, redactor).WriteTo(
                logger,
                LogLevel.Error,
                "The application commands could not be registered with scope {Scope}; the bot runs on with the commands Discord already holds",
                $"The application commands could not be registered with scope {scope}; the bot runs on with the commands Discord already holds",
                new KeyValuePair<string, object?>("Scope", scope));
            return RegistrationOutcome.Settled;
        }
    }

    private Task<IReadOnlyList<ApplicationCommand>> OverwriteAsync(CommandRegistration scope, CancellationToken cancellationToken)
    {
        var commands = services.GetRequiredService<ApplicationCommandServiceManager>();
        ulong? guildId = scope switch
        {
            CommandRegistration.Global => null,
            CommandRegistration.Guild => options.Value.GuildId ?? throw new InvalidOperationException($"{DiscordBotOptions.GuildIdKey} is not set."),
            CommandRegistration.Off or _ => throw new InvalidOperationException($"{DiscordBotOptions.RegistrationKey} names no scope to register commands in."),
        };
        return commands.RegisterCommandsAsync(client.Rest, client.Id, guildId, cancellationToken: cancellationToken);
    }

    [LoggerMessage(LogLevel.Information, "{Count} application commands registered with scope {Scope}")]
    private static partial void LogRegistered(ILogger logger, int count, CommandRegistration scope);
}
