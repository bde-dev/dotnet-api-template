using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace BdeDev.Testing;

/// <summary>
/// One app host shared by every test class in an xUnit collection. A derived fixture
/// starts what the app needs (a database container, a broker) in
/// <see cref="StartDependenciesAsync"/> and disposes it in
/// <see cref="WebApplicationFactory{TEntryPoint}.DisposeAsync"/>. When
/// <see cref="InitializeAsync"/> returns the app is booted, so the database is migrated
/// and the message storage built before the first test, whichever class runs first.
/// Disposing asks the app to stop and waits until it has, so its own shutdown and the
/// fixture's never run at once.
/// </summary>
public class ApiFixture<TEntryPoint> : WebApplicationFactory<TEntryPoint>, IAsyncLifetime
    where TEntryPoint : class
{
    private static readonly string _noLimit = int.MaxValue.ToString(CultureInfo.InvariantCulture);

    /// <summary>How long disposing waits for the app to stop before it fails.</summary>
    protected virtual TimeSpan StopTimeout => TimeSpan.FromSeconds(60);

    public virtual async ValueTask InitializeAsync()
    {
        await StartDependenciesAsync();
        _ = Services;
    }

    /// <summary>Starts what the app reads at boot; runs before the host is built.</summary>
    protected virtual ValueTask StartDependenciesAsync() => ValueTask.CompletedTask;

    protected override IHost CreateHost(IHostBuilder builder) => new HostTheAppStops(base.CreateHost(builder), StopTimeout);

    /// <summary>
    /// Lifts the app's request rate, because a whole suite reaches it as one caller within a minute.
    /// A derived fixture calls this first; a test of the rate sets it again with <c>WithWebHostBuilder</c>.
    /// </summary>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseSetting("HttpFloor:RequestsPerMinutePerSubject", _noLimit);
        builder.UseSetting("HttpFloor:RequestsPerMinutePerAddress", _noLimit);
    }
}
