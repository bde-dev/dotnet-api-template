using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace BdeDev.Testing;

/// <summary>
/// One app host shared by every test class in an xUnit collection. A derived fixture
/// starts what the app needs (a database container, a broker) in
/// <see cref="StartDependenciesAsync"/> and disposes it in
/// <see cref="WebApplicationFactory{TEntryPoint}.DisposeAsync"/>. When
/// <see cref="InitializeAsync"/> returns the app is booted, so the database is migrated
/// and the message storage built before the first test, whichever class runs first.
/// </summary>
public class ApiFixture<TEntryPoint> : WebApplicationFactory<TEntryPoint>, IAsyncLifetime
    where TEntryPoint : class
{
    public virtual async ValueTask InitializeAsync()
    {
        await StartDependenciesAsync();
        _ = Services;
    }

    /// <summary>Starts what the app reads at boot; runs before the host is built.</summary>
    protected virtual ValueTask StartDependenciesAsync() => ValueTask.CompletedTask;
}
