namespace BdeDev.Discord.Tests;

internal static class TelemetryText
{
    public static IReadOnlyList<string> Of(DiscordHost host)
    {
        var telemetry = host.Telemetry;
        return
        [
            .. telemetry.Spans.SelectMany(span => (IEnumerable<string>)
            [
                span.Name,
                span.StatusMessage,
                .. Texts(span.Attributes),
                .. Texts(span.Resource),
                .. span.Events.SelectMany(recorded => Texts(recorded.Attributes).Append(recorded.Name)),
            ]),
            .. telemetry.Logs.SelectMany(log => Texts(log.Attributes).Concat(Texts(log.Resource)).Append(log.Body).Append(log.Category)),
            .. telemetry.MetricPoints.SelectMany(point => Texts(point.Attributes).Concat(Texts(point.Resource)).Append(point.Name)),
        ];
    }

    private static IEnumerable<string> Texts(IReadOnlyDictionary<string, string> attributes) =>
        attributes.SelectMany(attribute => (IEnumerable<string>)[attribute.Key, attribute.Value]);
}
