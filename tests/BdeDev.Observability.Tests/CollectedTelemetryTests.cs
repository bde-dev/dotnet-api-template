namespace BdeDev.Observability.Tests;

public sealed class CollectedTelemetryTests
{
    [Fact]
    public void ALineTheCollectorIsStillWritingIsLeftForTheNextRead()
    {
        var second = LogLine("second");
        var cutMidString = second[..(second.Length / 2)];

        var telemetry = CollectedTelemetry.Parse($"{LogLine("first")}\n{cutMidString}", traces: "", metrics: "");

        Assert.Equal(["first"], telemetry.Logs.Select(log => log.Body), StringComparer.Ordinal);
    }

    [Fact]
    public void EveryTerminatedLineIsParsed()
    {
        var telemetry = CollectedTelemetry.Parse($"{LogLine("first")}\n{LogLine("second")}\n", traces: "", metrics: "");

        Assert.Equal(["first", "second"], telemetry.Logs.Select(log => log.Body), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("{}\n", false)]
    [InlineData("{}\n{\"cut", true)]
    [InlineData("{\"cut", true)]
    public void AFileIsMidLineWhenItsLastLineHasNoNewline(string text, bool midLine) =>
        Assert.Equal(midLine, CollectedTelemetry.EndsMidLine(text));

    private static string LogLine(string body) =>
        $$$"""{"resourceLogs":[{"resource":{"attributes":[]},"scopeLogs":[{"logRecords":[{"severityNumber":9,"body":{"stringValue":"{{{body}}}"}}]}]}]}""";
}
