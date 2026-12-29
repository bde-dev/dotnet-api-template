using Microsoft.AspNetCore.Hosting;

namespace BdeDev.Testing.Valkey;

public static class ValkeyExtensions
{
    /// <summary>
    /// Points the app's <c>ConnectionStrings:{connectionStringName}</c> at <paramref name="valkey"/>,
    /// which must already be started. Call from <c>ConfigureWebHost</c>.
    /// </summary>
    public static IWebHostBuilder UseValkey(this IWebHostBuilder builder, ValkeyContainer valkey, string connectionStringName = "Cache")
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(valkey);
        return builder.UseSetting($"ConnectionStrings:{connectionStringName}", valkey.ConnectionString);
    }
}
