using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace BdeDev.Discord;

internal static class FinalOptions
{
    public static IServiceCollection ConfigureAfterTheApp<TOptions>(this IServiceCollection services, Action<TOptions, IServiceProvider> apply)
        where TOptions : class
    {
        services.TryAddTransient<IOptionsFactory<TOptions>, FinalOptionsFactory<TOptions>>();
        return services.AddSingleton(new FinalSetting<TOptions>(apply));
    }
}
