using System.Globalization;
using Microsoft.Extensions.Hosting;

namespace BdeDev.Api.Tests;

public sealed class EnvironmentLimitsTests
{
    private const int DefaultMaxBody = 1024 * 1024;
    private const int DefaultPerSubject = 100;
    private const int DefaultPerAddress = 50;

    [Fact]
    public async Task WithNothingSetTheDefaultsHold()
    {
        await using var host = await FloorHost.StartAsync(Environments.Production, Tokens.FromTestIssuer);
        using var alice = host.ClientOf("alice");
        using var bob = host.ClientOf("bob");
        using var anonymous = host.Client();

        using var atTheCap = await Floor.PostNoteAsync(alice, DefaultMaxBody);
        using var overTheCap = await Floor.PostNoteAsync(alice, DefaultMaxBody + 1);
        var subject = await Floor.StatusesAsync(bob, "/ok", DefaultPerSubject + 1);
        var address = await Floor.StatusesAsync(anonymous, "/ok", DefaultPerAddress + 1);

        Assert.Equal(HttpStatusCode.OK, atTheCap.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, overTheCap.StatusCode);
        AssertOnlyTheLastIsLimited(subject);
        AssertOnlyTheLastIsLimited(address);
    }

    [Fact]
    public async Task AnEnvironmentVariableChangesEachLimit()
    {
        await using var host = await FloorHost.StartAsync(
            Environments.Production,
            Tokens.FromTestIssuer,
            $"{Floor.MaxBody}={(2 * DefaultMaxBody).ToString(CultureInfo.InvariantCulture)}",
            $"{Floor.PerSubject}=5",
            $"{Floor.PerAddress}=3");
        using var alice = host.ClientOf("alice");
        using var bob = host.ClientOf("bob");
        using var anonymous = host.Client();

        using var atTheCap = await Floor.PostNoteAsync(alice, 2 * DefaultMaxBody);
        using var overTheCap = await Floor.PostNoteAsync(alice, (2 * DefaultMaxBody) + 1);

        Assert.Equal(HttpStatusCode.OK, atTheCap.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, overTheCap.StatusCode);
        AssertOnlyTheLastIsLimited(await Floor.StatusesAsync(bob, "/ok", 6));
        AssertOnlyTheLastIsLimited(await Floor.StatusesAsync(anonymous, "/ok", 4));
    }

    [Theory]
    [InlineData(Floor.MaxBody, "0")]
    [InlineData(Floor.MaxBody, "-1")]
    [InlineData(Floor.MaxBody, "1MB")]
    [InlineData(Floor.PerSubject, "0")]
    [InlineData(Floor.PerSubject, "many")]
    [InlineData(Floor.PerAddress, "0")]
    [InlineData(Floor.PerAddress, "99999999999")]
    [InlineData(Floor.TrustedProxies, "proxy.internal")]
    [InlineData(Floor.TrustedProxies, "10.0.0.1,nonsense")]
    [InlineData(Floor.TrustedProxies, "10.1")]
    [InlineData(Floor.TrustedProxies, "10.0.0.1/8")]
    [InlineData(Floor.TrustedProxies, "0.0.0.0/0")]
    [InlineData(Floor.TrustedProxies, "::/0")]
    [InlineData("HttpFloor__RequestsPerMinute", "10")]
    public async Task AValueThatCannotBeUsedStopsTheHostNamingTheSetting(string setting, string value)
    {
        var refusal = await Assert.ThrowsAnyAsync<InvalidOperationException>(async () =>
        {
            await using var host = await FloorHost.StartAsync($"{setting}={value}");
        });

        Assert.Contains(setting.Split("__")[1], refusal.ToString(), StringComparison.Ordinal);
    }

    private static void AssertOnlyTheLastIsLimited(HttpStatusCode[] statuses)
    {
        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses[..^1]);
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }
}
