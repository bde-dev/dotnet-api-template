using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace BdeDev.Discord.Interactions;

internal sealed class FailureAccount(Exception exception, Redactor redactor)
{
    private readonly string _message = redactor.MessageOf(exception);
    private readonly string _detail = redactor.RedactTokens(Describe(exception, redactor));

    public string ExceptionType { get; } = exception.GetType().ToString();

    public ActivityEvent AsEvent() => new("exception", tags: [.. Attributes()]);

    public void WriteTo(ILogger logger, LogLevel level, string template, string text, params IEnumerable<KeyValuePair<string, object?>> values)
    {
        KeyValuePair<string, object?>[] state =
        [
            .. values,
            .. Attributes(),
            new("Failure", _detail),
            new("{OriginalFormat}", $"{template}: {{Failure:l}}"),
        ];
        logger.Log(level, default, state, exception: null, (_, _) => $"{text}: {_detail}");
    }

    private static string Describe(Exception exception, Redactor redactor)
    {
        IEnumerable<Exception> causes = exception switch
        {
            AggregateException aggregate => aggregate.InnerExceptions,
            { InnerException: { } inner } => [inner],
            _ => [],
        };

        return string.Join(
            Environment.NewLine,
            [
                $"{exception.GetType()}: {redactor.MessageOf(exception)}",
                .. causes.Select(cause => $" ---> {Describe(cause, redactor)}{Environment.NewLine}   --- End of inner exception stack trace ---"),
                new StackTrace(exception, fNeedFileInfo: true).ToString().TrimEnd(),
            ]);
    }

    private IEnumerable<KeyValuePair<string, object?>> Attributes() =>
    [
        new("exception.type", ExceptionType),
        new("exception.message", _message),
        new("exception.stacktrace", _detail),
    ];
}
