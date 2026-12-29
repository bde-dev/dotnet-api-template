using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;

namespace BdeDev.Api;

internal sealed class HttpFloorSettings
{
    public const string Section = "HttpFloor";

    private const char ProxySeparator = ',';

    public long MaxRequestBodyBytes { get; set; } = 1024 * 1024;

    public int RequestsPerMinutePerSubject { get; set; } = 100;

    public int RequestsPerMinutePerAddress { get; set; } = 50;

    public string TrustedProxies { get; set; } = "";

    public static HttpFloorSettings Read(IConfiguration configuration)
    {
        var settings = configuration.GetSection(Section).Get<HttpFloorSettings>(binder => binder.ErrorOnUnknownConfiguration = true)
            ?? new HttpFloorSettings();
        RequireAtLeastOne(nameof(MaxRequestBodyBytes), settings.MaxRequestBodyBytes);
        RequireAtLeastOne(nameof(RequestsPerMinutePerSubject), settings.RequestsPerMinutePerSubject);
        RequireAtLeastOne(nameof(RequestsPerMinutePerAddress), settings.RequestsPerMinutePerAddress);
        return settings;
    }

    public IReadOnlyList<IPNetwork> TrustedNetworks() =>
        [.. TrustedProxies.Split(ProxySeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(ParseProxy)];

    private static void RequireAtLeastOne(string name, long value)
    {
        if (value < 1)
        {
            throw new InvalidOperationException($"{Section}:{name} is {value.ToString(CultureInfo.InvariantCulture)}; use a whole number of at least 1.");
        }
    }

    private static IPNetwork ParseProxy(string entry)
    {
        var network = entry.Contains('/', StringComparison.Ordinal) ? entry : $"{entry}/{(entry.Contains(':', StringComparison.Ordinal) ? 128 : 32)}";
        return IPNetwork.TryParse(network, out var parsed) && parsed.PrefixLength > 0 && IsWrittenInFull(parsed, network)
            ? parsed
            : throw new InvalidOperationException(
                $"{Section}:{nameof(TrustedProxies)} holds '{entry}'; name each proxy itself by its IP address, such as 203.0.113.10, separated by commas. A network (address/length) trusts every machine in it to choose the address it is counted by, so name one only when nothing but proxies is in it; /0 is refused.");
    }

    private static bool IsWrittenInFull(IPNetwork parsed, string network) =>
        parsed.BaseAddress.AddressFamily != AddressFamily.InterNetwork
        || network.StartsWith($"{parsed.BaseAddress}/", StringComparison.Ordinal);
}
