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
    InteractionsEndpointCheck endpoint,
    IHostApplicationLifetime lifetime,
    IOptions<GatewayClientOptions> options,
    OpenInteractions openInteractions,
    Redactor redactor,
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
        try
        {
            await RegisterAndConnectAsync(stoppingToken);
        }
        catch (Exception exception) when (stoppingToken.IsCancellationRequested)
        {
            const string cutShort = "The host stopped before the bot had finished starting";
            new FailureAccount(exception, redactor).WriteTo(logger, LogLevel.Debug, cutShort, cutShort);
        }
    }

    private async Task RegisterAndConnectAsync(CancellationToken stoppingToken)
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
        if (!await ConnectAsync(stoppingToken))
        {
            LogGaveUp(logger);
            return;
        }

        await connection.FirstSession.WaitAsync(stoppingToken);
        await endpoint.WarnWhenDiscordSendsInteractionsElsewhereAsync(stoppingToken);
    }

    private Task CloseOnceAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _closed ??= CloseAndFinishAsync(cancellationToken);
        }
    }

    private async Task CloseAndFinishAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!connection.IsIdle)
            {
                await client.CloseAsync(cancellationToken: cancellationToken);
            }
        }
        finally
        {
            await FinishOpenInteractionsAsync(cancellationToken);
        }
    }

    private async Task FinishOpenInteractionsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await openInteractions.NoneLeftAsync().WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            LogInteractionsLeft(logger, openInteractions.Count);
        }
    }

    private async Task HostStartedAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = lifetime.ApplicationStarted.Register(started.SetResult);
        await started.Task.WaitAsync(stoppingToken);
    }

    private async Task<bool> ConnectAsync(CancellationToken stoppingToken)
    {
        var retries = options.Value.ReconnectStrategy ?? new ReconnectStrategy();
        foreach (var delay in retries.GetDelays().Prepend(TimeSpan.Zero))
        {
            await Task.Delay(delay, stoppingToken);
            if (_discordEndedTheSession)
            {
                return true;
            }

            try
            {
                await client.StartAsync(cancellationToken: stoppingToken);
                return true;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                new FailureAccount(exception, redactor).WriteTo(
                    logger,
                    LogLevel.Warning,
                    "The first connection to the Discord gateway failed with close code {CloseCode}",
                    $"The first connection to the Discord gateway failed with close code {CloseCode(connection.CloseStatus)}",
                    new KeyValuePair<string, object?>("CloseCode", CloseCode(connection.CloseStatus)));
                if (!connection.IsIdle)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string CloseCode(int? status) => status?.ToString(CultureInfo.InvariantCulture) ?? "none";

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
            LogSessionEnded(logger, CloseCode(closeCode));
        }

        return ValueTask.CompletedTask;
    }

    [LoggerMessage(LogLevel.Error, DiscordBotOptions.TokenKey + " cannot be used: {Reason}. The bot stays offline until the setting is replaced and the app restarted")]
    private static partial void LogUnusableToken(ILogger logger, string reason);

    [LoggerMessage(LogLevel.Error, "Discord ended the gateway session with close code {CloseCode}, which a reconnect cannot fix. The bot stays offline until it is corrected and restarted")]
    private static partial void LogSessionEnded(ILogger logger, string closeCode);

    [LoggerMessage(LogLevel.Error, "The bot could not connect to the Discord gateway and its reconnect strategy allows no further attempt. It stays offline until the app is restarted")]
    private static partial void LogGaveUp(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "The host stopped waiting with {Count} interactions still running; the people who started them get no answer")]
    private static partial void LogInteractionsLeft(ILogger logger, int count);
}
