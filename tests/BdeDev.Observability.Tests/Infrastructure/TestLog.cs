using Microsoft.Extensions.Logging;

namespace BdeDev.Observability.Tests.Infrastructure;

internal static partial class TestLog
{
    public static void Write(ILogger logger, LogLevel level, string marker)
    {
        switch (level)
        {
            case LogLevel.Trace:
                Trace(logger, marker);
                break;
            case LogLevel.Debug:
                Debug(logger, marker);
                break;
            case LogLevel.Information:
                Information(logger, marker);
                break;
            case LogLevel.Warning:
                Warning(logger, marker);
                break;
            case LogLevel.Error:
                Error(logger, marker);
                break;
            case LogLevel.Critical:
                Critical(logger, marker);
                break;
            case LogLevel.None:
            default:
                throw new ArgumentOutOfRangeException(nameof(level), level, "Not a level a line can be written at.");
        }
    }

    [LoggerMessage(Level = LogLevel.Trace, Message = "{Marker}")]
    public static partial void Trace(ILogger logger, string marker);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Marker}")]
    public static partial void Debug(ILogger logger, string marker);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Marker}")]
    public static partial void Information(ILogger logger, string marker);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Marker}")]
    public static partial void Warning(ILogger logger, string marker);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Marker}")]
    public static partial void Error(ILogger logger, string marker);

    [LoggerMessage(Level = LogLevel.Critical, Message = "{Marker}")]
    public static partial void Critical(ILogger logger, string marker);

    [LoggerMessage(Level = LogLevel.Information, Message = "ping served")]
    public static partial void PingServed(ILogger logger);
}
