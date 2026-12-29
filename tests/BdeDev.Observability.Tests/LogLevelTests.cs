using Microsoft.Extensions.Logging;

namespace BdeDev.Observability.Tests;

public sealed class LogLevelTests
{
    private const string Own = "Orders.Service";
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(20);

    public static TheoryData<string, LogLevel> AcceptedNames => new()
    {
        { "Trace", LogLevel.Trace },
        { "trace", LogLevel.Trace },
        { "Verbose", LogLevel.Trace },
        { "Debug", LogLevel.Debug },
        { "DEBUG", LogLevel.Debug },
        { "Information", LogLevel.Information },
        { "Info", LogLevel.Information },
        { "info", LogLevel.Information },
        { "Warning", LogLevel.Warning },
        { "Warn", LogLevel.Warning },
        { "Error", LogLevel.Error },
        { "Critical", LogLevel.Critical },
        { "Fatal", LogLevel.Critical },
        { "critical", LogLevel.Critical },
    };

    [Fact]
    public async Task NothingSetExportsInformationAndDropsDebug()
    {
        using var receiver = new OtlpReceiver();
        await using var host = await ObservedHost.StartAsync(environmentAssignments: Collector(receiver));

        var exported = await WriteAllLevelsAsync(host, receiver);

        Assert.Equal([LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical], exported);
    }

    [Theory]
    [MemberData(nameof(AcceptedNames))]
    public async Task EveryAcceptedNameMapsToItsLevel(string name, LogLevel lowest)
    {
        using var receiver = new OtlpReceiver();
        await using var host = await ObservedHost.StartAsync(environmentAssignments: [.. Collector(receiver), $"LOG_LEVEL={name}"]);

        var exported = await WriteAllLevelsAsync(host, receiver);

        Assert.Equal(AllLevels.Where(level => level >= lowest), exported);
    }

    [Fact]
    public async Task AnEnvironmentVariableBeatsABakedAppsettingsValue()
    {
        using var receiver = new OtlpReceiver();
        await using var host = await ObservedHost.StartAsync(
            bakedAppsettings: """{ "LOG_LEVEL": "Error" }""",
            environmentAssignments: [.. Collector(receiver), "LOG_LEVEL=Debug"]);

        var exported = await WriteAllLevelsAsync(host, receiver);

        Assert.Equal(AllLevels.Where(level => level >= LogLevel.Debug), exported);
    }

    [Fact]
    public async Task AppsettingsAloneSetTheLevel()
    {
        using var receiver = new OtlpReceiver();
        await using var host = await ObservedHost.StartAsync(
            bakedAppsettings: """{ "LOG_LEVEL": "Warning" }""",
            environmentAssignments: Collector(receiver));

        var exported = await WriteAllLevelsAsync(host, receiver);

        Assert.Equal([LogLevel.Warning, LogLevel.Error, LogLevel.Critical], exported);
    }

    [Theory]
    [InlineData("Loud")]
    [InlineData("None")]
    [InlineData("2")]
    public async Task AValueThatIsNotALevelStopsTheHostNamingTheSetting(string value)
    {
        using var receiver = new OtlpReceiver();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var host = await ObservedHost.StartAsync(environmentAssignments: [.. Collector(receiver), $"LOG_LEVEL={value}"]);
        });

        Assert.Contains("LOG_LEVEL", failure.Message, StringComparison.Ordinal);
        Assert.Contains($"'{value}'", failure.Message, StringComparison.Ordinal);
        Assert.Contains("Information (or Info)", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Debug")]
    [InlineData("Trace")]
    public async Task TheLevelAppliesToEveryCategoryTheFrameworkIncluded(string level)
    {
        using var receiver = new OtlpReceiver();
        await using var host = await ObservedHost.StartAsync(environmentAssignments: [.. Collector(receiver), $"LOG_LEVEL={level}"]);
        var lowest = Enum.Parse<LogLevel>(level);

        var exported = await WriteThenDisposeAndCollectAsync(
            host,
            receiver,
            (Own, lowest),
            ("Microsoft.AspNetCore.Hosting", lowest),
            ("System.Net.Http.HttpClient", lowest),
            ("Microsoft", lowest),
            ("System", lowest));

        Assert.Equal(
            [(Own, lowest), ("Microsoft.AspNetCore.Hosting", lowest), ("System.Net.Http.HttpClient", lowest), ("Microsoft", lowest), ("System", lowest)],
            exported);
    }

    internal static string[] Collector(OtlpReceiver receiver) =>
    [
        $"OTEL_EXPORTER_OTLP_ENDPOINT={receiver.Endpoint}",
        "OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf",
    ];

    private static LogLevel[] AllLevels { get; } = [LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical];

    private static async Task<IReadOnlyList<LogLevel>> WriteAllLevelsAsync(ObservedHost host, OtlpReceiver receiver)
    {
        var exported = await WriteThenDisposeAndCollectAsync(host, receiver, [.. AllLevels.Select(level => (Own, level))]);
        return [.. exported.Select(line => line.Level)];
    }

    private static async Task<IReadOnlyList<(string Category, LogLevel Level)>> WriteThenDisposeAndCollectAsync(
        ObservedHost host,
        OtlpReceiver receiver,
        params (string Category, LogLevel Level)[] lines)
    {
        var run = Guid.NewGuid().ToString("N");
        var criticalSentinel = $"sentinel-{run}";
        for (var i = 0; i < lines.Length; i++)
        {
            var logger = host.Loggers.CreateLogger(lines[i].Category);
            TestLog.Write(logger, lines[i].Level, $"line-{i}-{run}");
        }

        TestLog.Critical(host.Logger, criticalSentinel);
        Assert.True(await OtlpReceiver.WaitForAsync(() => Has(receiver, criticalSentinel), _wait), "the Critical sentinel was never exported");
        await host.DisposeAsync();

        return [.. lines.Where((_, i) => Has(receiver, $"line-{i}-{run}"))];
    }

    private static bool Has(OtlpReceiver receiver, string marker) =>
        receiver.Logs.Any(log => log.Body.Contains(marker, StringComparison.Ordinal));
}
