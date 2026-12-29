using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCord.Gateway;
using NetCord.Hosting.Gateway;

namespace BdeDev.Discord.Interactions;

internal sealed class RedactingGatewayLogger(ILoggerFactory loggers, IOptions<GatewayClientOptions> gateway, AllowedExceptionMessages allowedMessages) : ILogger<GatewayClient>
{
    private readonly ILogger _logger = loggers.CreateLogger(typeof(GatewayClient).ToString());
    private readonly Redactor _redactor = new(gateway.Value.Token, allowedMessages);

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => _logger.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => _logger.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (exception is null)
        {
            _logger.Log(logLevel, eventId, state, exception, formatter);
            return;
        }

        var text = _redactor.RedactTokens(formatter(state, null)).TrimEnd();
        new FailureAccount(exception, _redactor).WriteTo(_logger, logLevel, "{Event:l}", text, new KeyValuePair<string, object?>("Event", text));
    }
}
