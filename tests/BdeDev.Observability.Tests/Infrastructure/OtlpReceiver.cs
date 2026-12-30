using System.IO.Compression;
using System.Net;
using System.Net.Sockets;

namespace BdeDev.Observability.Tests.Infrastructure;

public sealed class OtlpReceiver : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Lock _gate = new();
    private readonly List<OtlpPayload.Span> _spans = [];
    private readonly List<OtlpPayload.LogRecord> _logs = [];
    private readonly List<IReadOnlyDictionary<string, string>> _metricResources = [];
    private readonly List<string> _metricNames = [];
    private readonly List<OtlpPayload.MetricPoint> _metricPoints = [];
    private readonly List<string> _paths = [];

    public OtlpReceiver()
    {
        Endpoint = $"http://127.0.0.1:{FreePort()}";
        _listener.Prefixes.Add($"{Endpoint}/");
        _listener.Start();
        _ = Task.Run(AcceptAsync);
    }

    public string Endpoint { get; }

    public IReadOnlyList<string> Paths => Snapshot(_paths);

    public IReadOnlyList<OtlpPayload.Span> Spans => Snapshot(_spans);

    public IReadOnlyList<OtlpPayload.LogRecord> Logs => Snapshot(_logs);

    public IReadOnlyList<IReadOnlyDictionary<string, string>> MetricResources => Snapshot(_metricResources);

    public IReadOnlyList<string> MetricNames => Snapshot(_metricNames);

    public IReadOnlyList<OtlpPayload.MetricPoint> MetricPoints => Snapshot(_metricPoints);

    public static async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(50);
        }

        return condition();
    }

    public void Dispose() => _listener.Close();

    internal static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private List<T> Snapshot<T>(List<T> source)
    {
        lock (_gate)
        {
            return [.. source];
        }
    }

    private async Task AcceptAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            await HandleAsync(context);
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        using var body = new MemoryStream();
        await context.Request.InputStream.CopyToAsync(body);
        var bytes = body.ToArray();
        if (string.Equals(context.Request.Headers["Content-Encoding"], "gzip", StringComparison.OrdinalIgnoreCase))
        {
            using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            await gzip.CopyToAsync(plain);
            bytes = plain.ToArray();
        }

        var path = context.Request.Url?.AbsolutePath ?? string.Empty;
        lock (_gate)
        {
            _paths.Add(path);
            switch (path)
            {
                case "/v1/traces":
                    _spans.AddRange(OtlpPayload.Spans(bytes));
                    break;
                case "/v1/logs":
                    _logs.AddRange(OtlpPayload.Logs(bytes));
                    break;
                case "/v1/metrics":
                    _metricResources.AddRange(OtlpPayload.MetricResources(bytes));
                    _metricNames.AddRange(OtlpPayload.MetricNames(bytes));
                    _metricPoints.AddRange(OtlpPayload.MetricPoints(bytes));
                    break;
                default:
                    break;
            }
        }

        context.Response.StatusCode = 200;
        context.Response.ContentType = "application/x-protobuf";
        context.Response.Close();
    }
}
