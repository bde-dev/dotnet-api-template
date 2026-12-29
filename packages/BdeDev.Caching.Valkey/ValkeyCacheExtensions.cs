using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BdeDev.Caching.Valkey;

/// <summary>The house HybridCache with Valkey as its distributed tier.</summary>
public static class ValkeyCacheExtensions
{
    /// <summary>The name under <c>ConnectionStrings</c> that holds the Valkey endpoint.</summary>
    public const string ConnectionStringName = "Cache";

    /// <summary>
    /// Registers the house HybridCache (<see cref="CacheExtensions.AddCache"/>) over a Valkey
    /// distributed tier read from <c>ConnectionStrings:Cache</c>; the app refuses to start without it.
    /// </summary>
    /// <param name="builder">The application builder.</param>
    public static WebApplicationBuilder AddValkeyCache(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOptions<RedisCacheOptions>()
            .Configure<IConfiguration>((options, configuration) => options.Configuration = configuration.GetConnectionString(ConnectionStringName))
            .Validate(
                options => !string.IsNullOrEmpty(options.Configuration),
                $"ConnectionStrings:{ConnectionStringName} is required: the Valkey endpoint HybridCache uses as its distributed tier.")
            .ValidateOnStart();
        builder.Services.AddStackExchangeRedisCache(_ => { });
        return builder.AddCache();
    }
}
