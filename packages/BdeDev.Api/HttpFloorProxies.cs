using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging;
using IPNetwork = System.Net.IPNetwork;

namespace BdeDev.Api;

internal sealed partial class HttpFloorProxies(IReadOnlyList<IPNetwork> trusted, ILogger logger)
{
    private int _warned;

    public static IPAddress? WithoutIPv4Mapping(IPAddress? address) =>
        address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;

    public ForwardedHeadersOptions BelieveOnlyTheTrusted()
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = trusted.Count > 0 ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto : ForwardedHeaders.None,
            ForwardLimit = null,
        };
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var network in trusted)
        {
            options.KnownIPNetworks.Add(network);
        }

        return options;
    }

    public Task WarnOnceOfAnUntrustedSender(HttpContext context, RequestDelegate next)
    {
        var headers = context.Request.Headers;
        if (headers.ContainsKey(ForwardedHeadersDefaults.XForwardedForHeaderName) || headers.ContainsKey(ForwardedHeadersDefaults.XForwardedProtoHeaderName))
        {
            var sender = WithoutIPv4Mapping(context.Connection.RemoteIpAddress);
            if (sender is not null && !trusted.Any(network => network.Contains(sender)) && Interlocked.Exchange(ref _warned, 1) == 0)
            {
                LogUntrustedSender(logger, sender);
            }
        }

        return next(context);
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Ignored a forwarded header from {Sender}, which HttpFloor__TrustedProxies does not name. If that is this service's proxy, every anonymous visitor behind it shares one request rate until the setting names it; a stranger can send one too, so check that the address is your proxy's before naming it. This is logged once.")]
    private static partial void LogUntrustedSender(ILogger logger, IPAddress sender);
}
