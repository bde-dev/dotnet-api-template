using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace BdeDev.Caching;

/// <summary>HybridCache with the house entry lifetimes.</summary>
public static class CacheExtensions
{
    /// <summary>The longest an entry lives in any tier.</summary>
    public static readonly TimeSpan Expiration = TimeSpan.FromMinutes(5);

    /// <summary>The longest an entry lives in the process's own memory.</summary>
    public static readonly TimeSpan LocalExpiration = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Registers <see cref="HybridCache"/> with entries that expire after <see cref="Expiration"/>
    /// and after <see cref="LocalExpiration"/> in process. A distributed cache registered before or
    /// after this call becomes its second tier.
    /// </summary>
    /// <param name="builder">The application builder.</param>
    public static WebApplicationBuilder AddCache(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddHybridCache(options => options.DefaultEntryOptions = new HybridCacheEntryOptions
        {
            Expiration = Expiration,
            LocalCacheExpiration = LocalExpiration,
        });
        return builder;
    }
}
