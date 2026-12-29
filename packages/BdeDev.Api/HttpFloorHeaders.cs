using Microsoft.AspNetCore.Http;

namespace BdeDev.Api;

internal static class HttpFloorHeaders
{
    private const string EveryFeatureDenied =
        "accelerometer=(), ambient-light-sensor=(), autoplay=(), battery=(), camera=(), cross-origin-isolated=(), "
        + "display-capture=(), document-domain=(), encrypted-media=(), execution-while-not-rendered=(), "
        + "execution-while-out-of-viewport=(), fullscreen=(), geolocation=(), gyroscope=(), keyboard-map=(), "
        + "magnetometer=(), microphone=(), midi=(), navigation-override=(), payment=(), picture-in-picture=(), "
        + "publickey-credentials-get=(), screen-wake-lock=(), sync-xhr=(), usb=(), web-share=(), xr-spatial-tracking=()";

    public static Task SetOnEveryResponse(HttpContext context, RequestDelegate next)
    {
        var setBeforeAnErrorClearsTheResponse = context.Response.Headers.StrictTransportSecurity;
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.StrictTransportSecurity = setBeforeAnErrorClearsTheResponse;
            headers.CacheControl = "no-store";
            headers.ContentSecurityPolicy = "frame-ancestors 'none'";
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = EveryFeatureDenied;
            return Task.CompletedTask;
        });
        return next(context);
    }
}
