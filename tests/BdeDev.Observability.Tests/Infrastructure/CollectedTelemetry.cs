using System.Text.Json;

namespace BdeDev.Observability.Tests.Infrastructure;

public sealed record CollectedTelemetry(
    IReadOnlyList<CollectedTelemetry.Log> Logs,
    IReadOnlyList<CollectedTelemetry.Span> Spans,
    IReadOnlyList<CollectedTelemetry.Metric> Metrics)
{
    public sealed record Log(string TraceId, int SeverityNumber, string Body, IReadOnlyDictionary<string, string> Resource);

    public sealed record Span(
        string TraceId,
        string Name,
        int Kind,
        IReadOnlyDictionary<string, string> Attributes,
        IReadOnlyDictionary<string, string> Resource)
    {
        private const int ServerKind = 2;
        private const int ClientKind = 3;

        public bool IsServer => Kind == ServerKind;

        public bool IsClient => Kind == ClientKind;
    }

    public sealed record Metric(string Name, IReadOnlyDictionary<string, string> Resource);

    public static CollectedTelemetry Parse(string logs, string traces, string metrics) => new(
        [.. Records(logs, "resourceLogs", "scopeLogs", "logRecords", (record, resource) => new Log(
            Text(record, "traceId"),
            record.TryGetProperty("severityNumber", out var severity) ? severity.GetInt32() : 0,
            record.TryGetProperty("body", out var body) ? TextOfPopulatedMember(body) : string.Empty,
            resource))],
        [.. Records(traces, "resourceSpans", "scopeSpans", "spans", (span, resource) => new Span(
            Text(span, "traceId"),
            Text(span, "name"),
            span.TryGetProperty("kind", out var kind) ? kind.GetInt32() : 0,
            Attributes(span),
            resource))],
        [.. Records(metrics, "resourceMetrics", "scopeMetrics", "metrics", (metric, resource) => new Metric(Text(metric, "name"), resource))]);

    public static bool EndsMidLine(string jsonLines)
    {
        ArgumentNullException.ThrowIfNull(jsonLines);
        return jsonLines.Length > 0 && !jsonLines.EndsWith('\n');
    }

    private static IEnumerable<T> Records<T>(
        string jsonLines,
        string resourceKey,
        string scopeKey,
        string recordKey,
        Func<JsonElement, IReadOnlyDictionary<string, string>, T> read)
    {
        var terminatedLines = EndsMidLine(jsonLines) ? jsonLines[..(jsonLines.LastIndexOf('\n') + 1)] : jsonLines;
        foreach (var line in terminatedLines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            using var document = JsonDocument.Parse(line);
            foreach (var resourceEnvelope in Items(document.RootElement, resourceKey))
            {
                var resource = ResourceAttributes(resourceEnvelope);
                foreach (var scope in Items(resourceEnvelope, scopeKey))
                {
                    foreach (var record in Items(scope, recordKey))
                    {
                        yield return read(record, resource);
                    }
                }
            }
        }
    }

    private static Dictionary<string, string> ResourceAttributes(JsonElement resourceEnvelope) =>
        resourceEnvelope.TryGetProperty("resource", out var resource) ? Attributes(resource) : [with(StringComparer.Ordinal)];

    private static Dictionary<string, string> Attributes(JsonElement owner)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in Items(owner, "attributes"))
        {
            attributes[Text(attribute, "key")] = TextOfPopulatedMember(attribute.GetProperty("value"));
        }

        return attributes;
    }

    private static IEnumerable<JsonElement> Items(JsonElement parent, string name)
    {
        if (parent.TryGetProperty(name, out var items))
        {
            foreach (var item in items.EnumerateArray())
            {
                yield return item;
            }
        }
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.GetString() ?? string.Empty : string.Empty;

    private static string TextOfPopulatedMember(JsonElement anyValue) =>
        anyValue.EnumerateObject().Select(member => member.Value.ToString()).FirstOrDefault() ?? string.Empty;
}
