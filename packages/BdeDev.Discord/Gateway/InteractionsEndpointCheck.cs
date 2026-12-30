using Microsoft.Extensions.Logging;
using NetCord.Gateway;

namespace BdeDev.Discord.Gateway;

internal sealed partial class InteractionsEndpointCheck(GatewayClient client, TimeProvider clock, Redactor redactor, ILogger<InteractionsEndpointCheck> logger)
{
    private static readonly TimeSpan _giveUpAfter = TimeSpan.FromSeconds(30);

    public async Task WarnWhenDiscordSendsInteractionsElsewhereAsync(CancellationToken stoppingToken)
    {
        using var limit = new CancellationTokenSource(_giveUpAfter, clock);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, limit.Token);
        try
        {
            var application = await client.Rest.GetCurrentApplicationAsync(cancellationToken: deadline.Token);
            if (!string.IsNullOrWhiteSpace(application.InteractionsEndpointUrl))
            {
                LogInteractionsGoElsewhere(logger);
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            const string unread = "The application's own record could not be read, so nothing is known about its Interactions Endpoint URL";
            new FailureAccount(exception, redactor).WriteTo(logger, LogLevel.Debug, unread, unread);
        }
    }

    [LoggerMessage(LogLevel.Warning, "This bot will receive no commands or clicks: its application has an Interactions Endpoint URL, so Discord sends them there and people read that the application did not respond. Clear that field on the application's General Information page in the Discord developer portal")]
    private static partial void LogInteractionsGoElsewhere(ILogger logger);
}
