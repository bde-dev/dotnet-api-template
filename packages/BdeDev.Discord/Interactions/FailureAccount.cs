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
            .. WithCauses(exception).SelectMany(FaultCodes.Of).DistinctBy(code => code.Key, StringComparer.Ordinal),
            new("Failure", _detail),
            new("{OriginalFormat}", $"{template}: {{Failure:l}}"),
        ];
        logger.Log(level, default, state, exception: null, (_, _) => $"{text}: {_detail}");
    }

    private static Exception[] CausesOf(Exception exception) => exception switch
    {
        AggregateException aggregate => [.. aggregate.InnerExceptions],
        { InnerException: { } inner } => [inner],
        _ => [],
    };

    private static IEnumerable<Exception> WithCauses(Exception exception) =>
        CausesOf(exception).SelectMany(WithCauses).Prepend(exception);

    private static string Describe(Exception exception, Redactor redactor) => string.Join(
        Environment.NewLine,
        [
            $"{exception.GetType()}{CodesOf(exception)}: {redactor.MessageOf(exception)}",
            .. CausesOf(exception).Select(cause => $" ---> {Describe(cause, redactor)}{Environment.NewLine}   --- End of inner exception stack trace ---"),
            new StackTrace(exception, fNeedFileInfo: true).ToString().TrimEnd(),
        ]);

    private static string CodesOf(Exception exception)
    {
        var codes = string.Join(", ", FaultCodes.Of(exception).Select(code => $"{code.Key}={code.Value}"));
        return codes.Length == 0 ? "" : $" ({codes})";
    }

    private IEnumerable<KeyValuePair<string, object?>> Attributes() =>
    [
        new("exception.type", ExceptionType),
        new("exception.message", _message),
        new("exception.stacktrace", _detail),
    ];
}
