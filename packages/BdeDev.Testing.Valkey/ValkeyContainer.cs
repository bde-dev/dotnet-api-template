using Testcontainers.Redis;

namespace BdeDev.Testing.Valkey;

/// <summary>
/// One Valkey for a test collection. Start it from the fixture's <c>InitializeAsync</c>,
/// hand it to <see cref="ValkeyExtensions.UseValkey"/>, dispose it with the fixture.
/// </summary>
public sealed class ValkeyContainer : IAsyncDisposable
{
    private RedisContainer? _container;

    /// <summary>Image for the throwaway cache; pin it to what production runs.</summary>
    public string Image { get; init; } = "valkey/valkey:8.1-alpine";

    public string ConnectionString =>
        (_container ?? throw new InvalidOperationException("The Valkey container starts in StartAsync.")).GetConnectionString();

    public async Task StartAsync()
    {
        _container ??= new RedisBuilder(Image).Build();
        await _container.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}
