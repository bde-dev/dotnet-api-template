using System.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCord.Gateway;
using NetCord.Gateway.ReconnectStrategies;
using NetCord.Hosting.Gateway;

namespace BdeDev.Discord.Gateway;

internal sealed partial class GatewayLifecycle(
    GatewayClient client,
    GatewayConnection connection,
    CommandRegistrar registrar,
    IHostApplicationLifetime lifetime,
    IOptions<GatewayClientOptions> options,
    ILogger<GatewayLifecycle> logger) : BackgroundService
{
    private const int AuthenticationFailed = 4004;

    private readonly Lock _gate = new();
    private volatile bool _discordEndedTheSession;
    private Task? _closed;

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await CloseOnceAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await HostStartedAsync(stoppingToken);
        if (client.Token is MalformedToken)
        {
            LogUnusableToken(logger, "it is malformed");
            return;
        }

        if (await registrar.RegisterAsync(stoppingToken) is RegistrationOutcome.TokenRejected)
        {
            LogUnusableToken(logger, "Discord answered 401 to it");
            return;
        }

        client.Disconnect += ReportASessionDiscordEndedAsync;
        await ConnectAsync(stoppingToken);
    }

    private Task CloseOnceAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _closed ??= connection.IsIdle ? Task.CompletedTask : client.CloseAsync(cancellationToken: cancellationToken).AsTask();
        }
    }

    private async Task HostStartedAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = lifetime.ApplicationStarted.Register(started.SetResult);
        await started.Task.WaitAsync(stoppingToken);
    }

    private async Task ConnectAsync(CancellationToken stoppingToken)
    {
        var strategy = options.Value.ReconnectStrategy ?? new ReconnectStrategy();
        foreach (var delay in strategy.GetDelays())
        {
            await Task.Delay(delay, stoppingToken);
            if (_discordEndedTheSession)
            {
                return;
            }

            try
            {
                await client.StartAsync(cancellationToken: stoppingToken);
                return;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogConnectFailed(logger, exception);
                if (!connection.IsIdle)
                {
                    return;
                }
            }
        }
    }

    private ValueTask ReportASessionDiscordEndedAsync(DisconnectEventArgs disconnect)
    {
        if (disconnect.Reconnect)
        {
            return ValueTask.CompletedTask;
        }

        _discordEndedTheSession = true;
        var closeCode = (int?)disconnect.CloseStatus;
        if (closeCode is AuthenticationFailed)
        {
            LogUnusableToken(logger, "the gateway closed with 4004, authentication failed");
        }
        else
        {
            LogSessionEnded(logger, closeCode?.ToString(CultureInfo.InvariantCulture) ?? "none");
        }

        return ValueTask.CompletedTask;
    }

    [LoggerMessage(LogLevel.Error, DiscordBotOptions.TokenKey + " cannot be used: {Reason}. The bot stays offline until the setting is replaced and the app restarted")]
    private static partial void LogUnusableToken(ILogger logger, string reason);

    [LoggerMessage(LogLevel.Error, "Discord ended the gateway session with close code {CloseCode}, which a reconnect cannot fix. The bot stays offline until it is corrected and restarted")]
    private static partial void LogSessionEnded(ILogger logger, string closeCode);

    [LoggerMessage(LogLevel.Warning, "The first connection to the Discord gateway failed")]
    private static partial void LogConnectFailed(ILogger logger, Exception exception);
}
