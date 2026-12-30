using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace BdeDev.Api;

internal static class HttpFloorHeaders
{
    private const string FrameAncestors = "frame-ancestors";
    private const string NoFraming = $"{FrameAncestors} 'none'";
    private const string EveryFeatureDenied =
        "accelerometer=(), ambient-light-sensor=(), autoplay=(), battery=(), camera=(), cross-origin-isolated=(), "
        + "display-capture=(), document-domain=(), encrypted-media=(), execution-while-not-rendered=(), "
        + "execution-while-out-of-viewport=(), fullscreen=(), geolocation=(), gyroscope=(), keyboard-map=(), "
        + "magnetometer=(), microphone=(), midi=(), navigation-override=(), payment=(), picture-in-picture=(), "
        + "publickey-credentials-get=(), screen-wake-lock=(), sync-xhr=(), usb=(), web-share=(), xr-spatial-tracking=()";

    private static readonly char[] _betweenDirectives = [';', ','];
    private static readonly char[] _whitespace = [' ', '\t', '\n', '\f', '\r'];

    public static Task SetOnEveryResponse(HttpContext context, RequestDelegate next)
    {
        var setBeforeAnErrorClearsTheResponse = context.Response.Headers.StrictTransportSecurity;
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            if (setBeforeAnErrorClearsTheResponse.Count > 0)
            {
                headers.StrictTransportSecurity = setBeforeAnErrorClearsTheResponse;
            }

            headers.CacheControl = "no-store";
            headers.ContentSecurityPolicy = DenyingFraming(headers.ContentSecurityPolicy);
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = EveryFeatureDenied;
            return Task.CompletedTask;
        });
        return next(context);
    }

    private static StringValues DenyingFraming(StringValues policies) =>
        policies.Any(SpeaksOfFraming) ? policies : StringValues.Concat(policies, NoFraming);

    private static bool SpeaksOfFraming(string? policy) =>
        policy is not null && policy
            .Split(_betweenDirectives, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(directive => string.Equals(directive.Split(_whitespace, 2)[0], FrameAncestors, StringComparison.OrdinalIgnoreCase));
}
