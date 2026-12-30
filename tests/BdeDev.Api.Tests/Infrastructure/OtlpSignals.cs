using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace BdeDev.Api.Tests.Infrastructure;

public sealed class OtlpSignals : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<(string Signal, string Payload)> _received;

    private OtlpSignals(WebApplication app, ConcurrentQueue<(string Signal, string Payload)> received)
    {
        _app = app;
        _received = received;
    }

    public string Endpoint => _app.Urls.Single();

    public static async Task<OtlpSignals> StartAsync()
    {
        var received = new ConcurrentQueue<(string Signal, string Payload)>();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = Path.GetTempPath() });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.MapPost("/v1/{signal}", async (string signal, HttpRequest request) =>
        {
            using var payload = new MemoryStream();
            await request.Body.CopyToAsync(payload, request.HttpContext.RequestAborted);
            received.Enqueue((signal, Encoding.Latin1.GetString(payload.ToArray())));
            return Results.Bytes([], "application/x-protobuf");
        });
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new OtlpSignals(app, received);
    }

    public static string AsSent(ActivityTraceId trace)
    {
        var bytes = new byte[16];
        trace.CopyTo(bytes);
        return Encoding.Latin1.GetString(bytes);
    }

    public bool Holds(string signal, params string[] texts) =>
        _received.Any(entry => string.Equals(entry.Signal, signal, StringComparison.Ordinal)
            && texts.All(text => entry.Payload.Contains(text, StringComparison.Ordinal)));

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
