using Microsoft.Extensions.Logging;
using NetCord.Logging;
using NetCord.Rest;
using HostLogLevel = Microsoft.Extensions.Logging.LogLevel;
using NetCordLogLevel = NetCord.Logging.LogLevel;

namespace BdeDev.Discord.Interactions;

internal sealed class RedactingRestLogger(ILogger<RestClient> logger, Redactor redactor) : IRestLogger
{
    public void Log<TState>(NetCordLogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var level = (HostLogLevel)logLevel;
        if (!logger.IsEnabled(level))
        {
            return;
        }

        var text = redactor.RedactTokens(formatter(state, null));
        if (exception is null)
        {
            logger.Log(level, default, text, exception: null, static (redacted, _) => redacted);
            return;
        }

        new FailureAccount(exception, redactor).WriteTo(logger, level, "{Request:l}", text, new KeyValuePair<string, object?>("Request", text));
    }

    public bool IsEnabled(NetCordLogLevel logLevel) => logger.IsEnabled((HostLogLevel)logLevel);
}
