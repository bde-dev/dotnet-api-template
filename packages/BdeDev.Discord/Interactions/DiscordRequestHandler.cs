using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using NetCord.Rest;
using OpenTelemetry;

namespace BdeDev.Discord.Interactions;

internal sealed partial class DiscordRequestHandler(IRestRequestHandler transport, Redactor redactor, ConcurrentDictionary<ulong, OpenInteraction> openInteractions) : IRestRequestHandler
{
    private const int MatchTimeoutMilliseconds = 1000;

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        var address = request.RequestUri ?? throw new InvalidOperationException("A request to Discord has no address.");
        using var span = InteractionTracing.Source.StartActivity(request.Method.Method, ActivityKind.Client);
        span?.SetTag("http.request.method", request.Method.Method);
        span?.SetTag("server.address", address.Host);
        span?.SetTag("server.port", address.Port);
        span?.SetTag("url.full", redactor.RedactTokens(address.GetLeftPart(UriPartial.Path)));

        HttpResponseMessage response;
        try
        {
            using var transportSpanCarryingTheTokenIsNotRecorded = SuppressInstrumentationScope.Begin();
            response = await transport.SendAsync(request, cancellationToken);
        }
        catch (Exception exception)
        {
            MarkFailed(span, exception.GetType().ToString());
            throw;
        }

        var status = (int)response.StatusCode;
        span?.SetTag("http.response.status_code", status);
        if (!response.IsSuccessStatusCode)
        {
            MarkFailed(span, status.ToString(CultureInfo.InvariantCulture));
        }
        else if (InteractionAnsweredAt(address) is { } interactionId && openInteractions.TryGetValue(interactionId, out var answered))
        {
            answered.Acknowledge();
        }

        return response;
    }

    public void AddDefaultHeader(string name, IEnumerable<string> values) => transport.AddDefaultHeader(name, values);

    public void Dispose() => transport.Dispose();

    private static void MarkFailed(Activity? span, string errorType)
    {
        span?.SetTag("error.type", errorType);
        span?.SetStatus(ActivityStatusCode.Error);
    }

    private static ulong? InteractionAnsweredAt(Uri address) =>
        CallbackAddress().Match(address.AbsolutePath) is { Success: true } callback
        && ulong.TryParse(callback.Groups["id"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    [GeneratedRegex("/interactions/(?<id>[0-9]+)/[^/]+/callback$", RegexOptions.ExplicitCapture, MatchTimeoutMilliseconds)]
    private static partial Regex CallbackAddress();
}
