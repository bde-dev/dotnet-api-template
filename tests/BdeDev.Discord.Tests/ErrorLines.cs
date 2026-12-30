namespace BdeDev.Discord.Tests;

internal static class ErrorLines
{
    private const int ErrorSeverity = 17;
    private const string CategoryThatAnswersEveryUnhealthyProbe = "Microsoft.Extensions.Diagnostics.HealthChecks.DefaultHealthCheckService";

    public static IReadOnlyList<OtlpPayload.LogRecord> OfTheBot(OtlpReceiver telemetry) =>
        [.. Errors(telemetry).Where(log => !AnswersAProbe(log))];

    public static IReadOnlyList<OtlpPayload.LogRecord> OfTheProbes(OtlpReceiver telemetry) =>
        [.. Errors(telemetry).Where(AnswersAProbe)];

    public static void AssertNoneCarry(string secret, IEnumerable<OtlpPayload.LogRecord> logs) =>
        Assert.DoesNotContain(logs, log => log.Body.Contains(secret, StringComparison.Ordinal)
            || log.Attributes.Values.Any(value => value.Contains(secret, StringComparison.Ordinal)));

    private static IEnumerable<OtlpPayload.LogRecord> Errors(OtlpReceiver telemetry) =>
        telemetry.Logs.Where(log => log.SeverityNumber >= ErrorSeverity);

    private static bool AnswersAProbe(OtlpPayload.LogRecord log) =>
        string.Equals(log.Category, CategoryThatAnswersEveryUnhealthyProbe, StringComparison.Ordinal);
}
