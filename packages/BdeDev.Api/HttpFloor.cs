using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BdeDev.Api;

/// <summary>What every request meets before the service's own code, so that a service can face the public internet.</summary>
public static class HttpFloor
{
    private const string SubjectClaim = "sub";
    private const int OneCustomersIPv6Bytes = 64 / 8;
    private static readonly TimeSpan _window = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _strictTransportSecurityMaxAge = TimeSpan.FromDays(365);

    /// <summary>
    /// Puts the floor in front of everything added after it: security headers on every response and no
    /// <c>Server</c> header, HSTS over HTTPS outside Development, problem+json for unhandled exceptions
    /// and bare error statuses, a request rate for each caller, and a cap on the request body.
    /// Call it before any other middleware but <c>UsePathBase</c>, <c>UseRouting</c> and <c>UseCors</c>, which go
    /// before it when a service needs them, on a service that called <see cref="ApiExtensions.AddApi{TAssemblyMarker}"/>.
    /// The host refuses to start when <c>UseRouting</c> comes after it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The limits come from configuration, so an environment variable changes each one, and a value that
    /// cannot be used throws here, naming the setting, before the service listens:
    /// </para>
    /// <list type="bullet">
    /// <item><c>HttpFloor__MaxRequestBodyBytes</c>, 1048576 when unset. A larger body answers 413. An endpoint
    /// that takes more says so with <see cref="Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute"/>.</item>
    /// <item><c>HttpFloor__RequestsPerMinutePerSubject</c>, 100 when unset, for each token subject.</item>
    /// <item><c>HttpFloor__RequestsPerMinutePerAddress</c>, 50 when unset, for each client address, when the
    /// request is not authenticated. An IPv6 client is counted by its /64, the smallest network one customer
    /// holds, so changing address within it brings no fresh allowance. A caller over either rate answers 429 with <c>Retry-After</c>.
    /// Each running instance keeps its own count, and the endpoints of <see cref="Health.MapHealth"/> have no rate.</item>
    /// <item><c>HttpFloor__TrustedProxies</c>, none when unset: the comma-separated IP addresses of the proxies
    /// whose <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> are believed. Name the proxy itself. A network
    /// (address/length) is accepted, and every machine in it can then choose the address it is counted by. A service behind a proxy it does not
    /// name here sees the proxy as its one client, and logs one warning naming the proxy's address when a
    /// forwarded header arrives from it; a stranger can send one too, so check the address before naming it. This setting alone decides, so
    /// <c>ASPNETCORE_FORWARDEDHEADERS_ENABLED</c>, which believes every sender, has no effect.</item>
    /// </list>
    /// <para>
    /// The floor calls <c>UseAuthentication</c>, <c>UseRateLimiter</c> and <c>UseAuthorization</c> itself, the first and
    /// last when their services are registered, so that a caller is counted by subject and a refused one is counted
    /// too. A named rate policy the service registers works beside the floor's rate; the service adds no
    /// <c>UseRateLimiter</c> of its own, which would count every request twice. A service that answers other origins
    /// calls <c>UseCors</c> before the floor, because a preflight carries no token.
    /// </para>
    /// <para>
    /// A <c>Content-Security-Policy</c> the service sets is kept, and <c>frame-ancestors 'none'</c> is added to one
    /// that does not mention <c>frame-ancestors</c>.
    /// </para>
    /// </remarks>
    /// <param name="app">The built application.</param>
    public static WebApplication UseHttpFloor(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var settings = HttpFloorSettings.Read(app.Configuration);
        app.Services.GetRequiredService<HttpFloorOrder>().FloorIsAddedTo(app);

        ConfigureServer(app.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value, settings);
        app.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value.ForwardedHeaders = ForwardedHeaders.None;
        ConfigureHsts(app.Services.GetRequiredService<IOptions<HstsOptions>>().Value);

        var proxies = new HttpFloorProxies(settings.TrustedNetworks(), app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(HttpFloor)));
        app.Use(proxies.WarnOnceOfAnUntrustedSender);
        app.UseForwardedHeaders(proxies.BelieveOnlyTheTrusted());
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.Use(HttpFloorHeaders.SetOnEveryResponse);
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        if (app.Services.GetService<IAuthenticationSchemeProvider>() is not null)
        {
            app.UseAuthentication();
        }

        LimitEachCaller(app.Services.GetRequiredService<IOptions<RateLimiterOptions>>().Value, settings);
        app.UseRateLimiter();
        app.Use((context, next) => RefuseOversizedBody(context, next, settings.MaxRequestBodyBytes));
        if (app.Services.GetService<IAuthorizationHandlerProvider>() is not null)
        {
            app.UseAuthorization();
        }

        return app;
    }

    private static void ConfigureServer(KestrelServerOptions options, HttpFloorSettings settings)
    {
        options.AddServerHeader = false;
        options.Limits.MaxRequestBodySize = settings.MaxRequestBodyBytes;
    }

    private static void ConfigureHsts(HstsOptions options)
    {
        options.MaxAge = _strictTransportSecurityMaxAge;
        options.IncludeSubDomains = false;
        options.Preload = false;
    }

    private static void LimitEachCaller(RateLimiterOptions options, HttpFloorSettings settings)
    {
        var perCaller = PerCaller(settings);
        options.GlobalLimiter = options.GlobalLimiter is { } own ? PartitionedRateLimiter.CreateChained(perCaller, own) : perCaller;
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        var ownRefusal = options.OnRejected;
        options.OnRejected = (rejected, cancellationToken) =>
        {
            if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
            {
                rejected.HttpContext.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            }

            return ownRefusal?.Invoke(rejected, cancellationToken) ?? ValueTask.CompletedTask;
        };
    }

    private static PartitionedRateLimiter<HttpContext> PerCaller(HttpFloorSettings settings) =>
        PartitionedRateLimiter.Create<HttpContext, Caller>(context =>
        {
            var caller = CallerOf(context);
            return RateLimitPartition.GetFixedWindowLimiter(caller, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = caller.IsSubject ? settings.RequestsPerMinutePerSubject : settings.RequestsPerMinutePerAddress,
                Window = _window,
            });
        });

    private static Caller CallerOf(HttpContext context) =>
        context.User.Identity?.IsAuthenticated == true && context.User.FindFirst(SubjectClaim)?.Value is { Length: > 0 } subject
            ? new Caller(IsSubject: true, subject)
            : new Caller(IsSubject: false, AddressOf(context.Connection.RemoteIpAddress));

    private static string AddressOf(IPAddress? address) => HttpFloorProxies.WithoutIPv4Mapping(address) switch
    {
        null => "",
        { AddressFamily: AddressFamily.InterNetworkV6 } wide => NetworkOf(wide),
        var single => single.ToString(),
    };

    private static string NetworkOf(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, OneCustomersIPv6Bytes, bytes.Length - OneCustomersIPv6Bytes);
        return new IPAddress(bytes).ToString();
    }

    private static Task RefuseOversizedBody(HttpContext context, RequestDelegate next, long serviceLimit)
    {
        var server = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        var limit = server is null ? serviceLimit : server.MaxRequestBodySize;
        if (context.Request.ContentLength > limit)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return Task.CompletedTask;
        }

        if (context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true && context.Request.ContentLength is null && !HttpProtocol.IsHttp11(context.Request.Protocol))
        {
            KeepTheServersRefusalFromTheJsonReader(context.Request);
        }

        return next(context);
    }

    private static void KeepTheServersRefusalFromTheJsonReader(HttpRequest request) =>
        request.Body = new BufferedStream(request.Body);

    private readonly record struct Caller(bool IsSubject, string Name);
}
