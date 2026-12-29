namespace BdeDev.Discord.Interactions;

internal sealed class FailureAccount
{
    public FailureAccount(Exception exception, Redactor redactor)
    {
        ExceptionType = exception.GetType().ToString();
        Message = redactor.Redact(exception.Message);
        Detail = redactor.RedactTokens(Describe(exception, redactor));

        var original = exception.ToString();
        Loggable = string.Equals(redactor.Redact(original), original, StringComparison.Ordinal)
            ? exception
            : new RedactedException(Message, Detail);
    }

    public string ExceptionType { get; }

    public string Message { get; }

    public string Detail { get; }

    public Exception Loggable { get; }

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
                $"{exception.GetType()}: {redactor.Redact(exception.Message)}",
                .. causes.Select(cause => $" ---> {Describe(cause, redactor)}{Environment.NewLine}   --- End of inner exception stack trace ---"),
                exception.StackTrace ?? "",
            ]);
    }

    private sealed class RedactedException(string message, string detail) : Exception(message)
    {
        public override string ToString() => detail;
    }
}
