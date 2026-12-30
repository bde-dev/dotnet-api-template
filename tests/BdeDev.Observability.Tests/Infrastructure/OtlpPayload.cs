using System.Globalization;
using System.Text;

namespace BdeDev.Observability.Tests.Infrastructure;

public static class OtlpPayload
{
    public sealed record Span(
        string TraceId,
        string SpanId,
        string ParentSpanId,
        string Name,
        int Kind,
        int StatusCode,
        string StatusMessage,
        IReadOnlyDictionary<string, string> Attributes,
        IReadOnlyList<SpanEvent> Events,
        IReadOnlyDictionary<string, string> Resource)
    {
        private const int ClientKind = 3;
        private const int ErrorStatus = 2;

        public bool IsRoot => ParentSpanId.Length == 0;

        public bool IsClient => Kind == ClientKind;

        public bool IsError => StatusCode == ErrorStatus;
    }

    public sealed record SpanEvent(string Name, IReadOnlyDictionary<string, string> Attributes);

    public sealed record MetricPoint(
        string Name,
        double Value,
        IReadOnlyDictionary<string, string> Attributes,
        IReadOnlyDictionary<string, string> Resource);

    public sealed record LogRecord(
        string TraceId,
        int SeverityNumber,
        string Body,
        string Category,
        IReadOnlyDictionary<string, string> Resource,
        IReadOnlyDictionary<string, string> Attributes);

    private readonly record struct Field(int Number, int WireType, ulong Varint, ReadOnlyMemory<byte> Bytes);

    public static IEnumerable<Span> Spans(byte[] request)
    {
        foreach (var resourceSpans in Fields(request).Where(f => f.Number == ExportRequestField.ResourceBatches))
        {
            var resource = ResourceAttributes(resourceSpans.Bytes);
            foreach (var scopeSpans in Fields(resourceSpans.Bytes).Where(f => f.Number == ResourceBatchField.ScopeBatches))
            {
                foreach (var span in Fields(scopeSpans.Bytes).Where(f => f.Number == ScopeBatchField.Records))
                {
                    var fields = Fields(span.Bytes).ToList();
                    var status = Nested(fields, SpanField.Status);
                    yield return new Span(
                        Hex(fields, SpanField.TraceId),
                        Hex(fields, SpanField.SpanId),
                        Hex(fields, SpanField.ParentSpanId),
                        Text(fields, SpanField.Name),
                        (int)Varint(fields, SpanField.Kind),
                        (int)Varint(status, StatusField.Code),
                        Text(status, StatusField.Message),
                        KeyValues(fields.Where(f => f.Number == SpanField.Attributes)),
                        [.. fields.Where(f => f.Number == SpanField.Events).Select(f => Event([.. Fields(f.Bytes)]))],
                        resource);
                }
            }
        }
    }

    public static IEnumerable<LogRecord> Logs(byte[] request)
    {
        foreach (var resourceLogs in Fields(request).Where(f => f.Number == ExportRequestField.ResourceBatches))
        {
            var resource = ResourceAttributes(resourceLogs.Bytes);
            foreach (var scopeLogs in Fields(resourceLogs.Bytes).Where(f => f.Number == ResourceBatchField.ScopeBatches))
            {
                var category = Text(Nested([.. Fields(scopeLogs.Bytes)], ScopeBatchField.Scope), ScopeField.Name);
                foreach (var record in Fields(scopeLogs.Bytes).Where(f => f.Number == ScopeBatchField.Records))
                {
                    var fields = Fields(record.Bytes).ToList();
                    var body = fields.Where(f => f.Number == LogRecordField.Body).Select(f => AnyValue(f.Bytes)).FirstOrDefault() ?? "";
                    yield return new LogRecord(
                        Hex(fields, LogRecordField.TraceId),
                        (int)Varint(fields, LogRecordField.SeverityNumber),
                        body,
                        category,
                        resource,
                        KeyValues(fields.Where(f => f.Number == LogRecordField.Attributes)));
                }
            }
        }
    }

    public static IEnumerable<IReadOnlyDictionary<string, string>> MetricResources(byte[] request) =>
        Fields(request).Where(f => f.Number == ExportRequestField.ResourceBatches).Select(resourceMetrics => ResourceAttributes(resourceMetrics.Bytes));

    public static IEnumerable<string> MetricNames(byte[] request) =>
        Fields(request).Where(f => f.Number == ExportRequestField.ResourceBatches)
            .SelectMany(resourceMetrics => Fields(resourceMetrics.Bytes).Where(f => f.Number == ResourceBatchField.ScopeBatches))
            .SelectMany(scopeMetrics => Fields(scopeMetrics.Bytes).Where(f => f.Number == ScopeBatchField.Records))
            .Select(metric => Text([.. Fields(metric.Bytes)], MetricField.Name));

    public static IEnumerable<MetricPoint> MetricPoints(byte[] request)
    {
        foreach (var resourceMetrics in Fields(request).Where(f => f.Number == ExportRequestField.ResourceBatches))
        {
            var resource = ResourceAttributes(resourceMetrics.Bytes);
            foreach (var scopeMetrics in Fields(resourceMetrics.Bytes).Where(f => f.Number == ResourceBatchField.ScopeBatches))
            {
                foreach (var metric in Fields(scopeMetrics.Bytes).Where(f => f.Number == ScopeBatchField.Records))
                {
                    foreach (var point in Points([.. Fields(metric.Bytes)], resource))
                    {
                        yield return point;
                    }
                }
            }
        }
    }

    private static IEnumerable<MetricPoint> Points(List<Field> metric, Dictionary<string, string> resource)
    {
        var name = Text(metric, MetricField.Name);
        foreach (var data in metric.Where(f => f.Number is MetricField.Gauge or MetricField.Sum or MetricField.Histogram))
        {
            foreach (var point in Fields(data.Bytes).Where(f => f.Number == MetricDataField.Points))
            {
                var fields = Fields(point.Bytes).ToList();
                yield return data.Number == MetricField.Histogram
                    ? new MetricPoint(name, Varint(fields, HistogramPointField.Count), KeyValues(fields.Where(f => f.Number == HistogramPointField.Attributes)), resource)
                    : new MetricPoint(name, NumberOf(fields), KeyValues(fields.Where(f => f.Number == NumberPointField.Attributes)), resource);
            }
        }
    }

    private static double NumberOf(List<Field> point) => point.Exists(f => f.Number == NumberPointField.Double)
        ? BitConverter.UInt64BitsToDouble(Varint(point, NumberPointField.Double))
        : (long)Varint(point, NumberPointField.Int);

    private static SpanEvent Event(List<Field> fields) =>
        new(Text(fields, EventField.Name), KeyValues(fields.Where(f => f.Number == EventField.Attributes)));

    private static List<Field> Nested(List<Field> fields, int number) =>
        [.. fields.Where(f => f.Number == number).SelectMany(f => Fields(f.Bytes))];

    private static Dictionary<string, string> ResourceAttributes(ReadOnlyMemory<byte> resourceBatch) =>
        KeyValues(Fields(resourceBatch).Where(f => f.Number == ResourceBatchField.Resource).SelectMany(resource => Fields(resource.Bytes)).Where(f => f.Number == ResourceField.Attributes));

    private static Dictionary<string, string> KeyValues(IEnumerable<Field> attributes)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in attributes)
        {
            var fields = Fields(attribute.Bytes).ToList();
            var value = fields.Where(f => f.Number == KeyValueField.Value).Select(f => AnyValue(f.Bytes)).FirstOrDefault() ?? "";
            result[Text(fields, KeyValueField.Key)] = value;
        }

        return result;
    }

    private static string AnyValue(ReadOnlyMemory<byte> anyValue)
    {
        var field = Fields(anyValue).FirstOrDefault();
        return field.Number switch
        {
            AnyValueField.String => Encoding.UTF8.GetString(field.Bytes.Span),
            AnyValueField.Bool => field.Varint != 0 ? "true" : "false",
            AnyValueField.Int => ((long)field.Varint).ToString(CultureInfo.InvariantCulture),
            AnyValueField.Double => BitConverter.UInt64BitsToDouble(field.Varint).ToString(CultureInfo.InvariantCulture),
            _ => "",
        };
    }

    private static string Text(List<Field> fields, int number) =>
        fields.Where(f => f.Number == number).Select(f => Encoding.UTF8.GetString(f.Bytes.Span)).FirstOrDefault() ?? "";

    private static string Hex(List<Field> fields, int number) =>
        fields.Where(f => f.Number == number).Select(f => Convert.ToHexStringLower(f.Bytes.Span)).FirstOrDefault() ?? "";

    private static ulong Varint(List<Field> fields, int number) =>
        fields.Where(f => f.Number == number).Select(f => f.Varint).FirstOrDefault();

    private static IEnumerable<Field> Fields(ReadOnlyMemory<byte> data)
    {
        var offset = 0;
        while (offset < data.Length)
        {
            var key = ReadVarint(data.Span, ref offset);
            var number = (int)(key >> 3);
            var wireType = (int)(key & 7);
            switch (wireType)
            {
                case 0:
                    yield return new Field(number, wireType, ReadVarint(data.Span, ref offset), default);
                    break;
                case 1:
                    yield return new Field(number, wireType, BitConverter.ToUInt64(data.Span.Slice(offset, 8)), data.Slice(offset, 8));
                    offset += 8;
                    break;
                case 2:
                    var length = (int)ReadVarint(data.Span, ref offset);
                    yield return new Field(number, wireType, 0, data.Slice(offset, length));
                    offset += length;
                    break;
                case 5:
                    yield return new Field(number, wireType, BitConverter.ToUInt32(data.Span.Slice(offset, 4)), data.Slice(offset, 4));
                    offset += 4;
                    break;
                default:
                    throw new InvalidDataException($"Unsupported protobuf wire type {wireType}.");
            }
        }
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> data, ref int offset)
    {
        ulong result = 0;
        for (var shift = 0; ; shift += 7)
        {
            var next = data[offset++];
            result |= (ulong)(next & 0x7F) << shift;
            if ((next & 0x80) == 0)
            {
                return result;
            }
        }
    }

    private static class ExportRequestField
    {
        public const int ResourceBatches = 1;
    }

    private static class ResourceBatchField
    {
        public const int Resource = 1;
        public const int ScopeBatches = 2;
    }

    private static class ScopeField
    {
        public const int Name = 1;
    }

    private static class ScopeBatchField
    {
        public const int Scope = 1;
        public const int Records = 2;
    }

    private static class ResourceField
    {
        public const int Attributes = 1;
    }

    private static class SpanField
    {
        public const int TraceId = 1;
        public const int SpanId = 2;
        public const int ParentSpanId = 4;
        public const int Name = 5;
        public const int Kind = 6;
        public const int Attributes = 9;
        public const int Events = 11;
        public const int Status = 15;
    }

    private static class StatusField
    {
        public const int Message = 2;
        public const int Code = 3;
    }

    private static class EventField
    {
        public const int Name = 2;
        public const int Attributes = 3;
    }

    private static class LogRecordField
    {
        public const int SeverityNumber = 2;
        public const int Body = 5;
        public const int Attributes = 6;
        public const int TraceId = 9;
    }

    private static class MetricField
    {
        public const int Name = 1;
        public const int Gauge = 5;
        public const int Sum = 7;
        public const int Histogram = 9;
    }

    private static class MetricDataField
    {
        public const int Points = 1;
    }

    private static class NumberPointField
    {
        public const int Double = 4;
        public const int Int = 6;
        public const int Attributes = 7;
    }

    private static class HistogramPointField
    {
        public const int Count = 4;
        public const int Attributes = 9;
    }

    private static class KeyValueField
    {
        public const int Key = 1;
        public const int Value = 2;
    }

    private static class AnyValueField
    {
        public const int String = 1;
        public const int Bool = 2;
        public const int Int = 3;
        public const int Double = 4;
    }
}
