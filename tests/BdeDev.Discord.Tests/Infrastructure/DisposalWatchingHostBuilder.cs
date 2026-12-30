using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BdeDev.Discord.Tests.Infrastructure;

internal sealed class DisposalWatchingHostBuilder(IHostBuilder builder, Action disposed) : IHostBuilder
{
    public IDictionary<object, object> Properties => builder.Properties;

    public IHost Build() => new WatchedHost(builder.Build(), disposed);

    public IHostBuilder ConfigureHostConfiguration(Action<IConfigurationBuilder> configureDelegate) => After(builder.ConfigureHostConfiguration(configureDelegate));

    public IHostBuilder ConfigureAppConfiguration(Action<HostBuilderContext, IConfigurationBuilder> configureDelegate) => After(builder.ConfigureAppConfiguration(configureDelegate));

    public IHostBuilder ConfigureServices(Action<HostBuilderContext, IServiceCollection> configureDelegate) => After(builder.ConfigureServices(configureDelegate));

    public IHostBuilder ConfigureContainer<TContainerBuilder>(Action<HostBuilderContext, TContainerBuilder> configureDelegate) => After(builder.ConfigureContainer(configureDelegate));

    public IHostBuilder UseServiceProviderFactory<TContainerBuilder>(IServiceProviderFactory<TContainerBuilder> factory)
        where TContainerBuilder : notnull => After(builder.UseServiceProviderFactory(factory));

    public IHostBuilder UseServiceProviderFactory<TContainerBuilder>(Func<HostBuilderContext, IServiceProviderFactory<TContainerBuilder>> factory)
        where TContainerBuilder : notnull => After(builder.UseServiceProviderFactory(factory));

    private DisposalWatchingHostBuilder After(IHostBuilder configured) => ReferenceEquals(configured, builder) ? this : new(configured, disposed);

    private sealed class WatchedHost(IHost host, Action disposed) : IHost
    {
        public IServiceProvider Services => host.Services;

        public Task StartAsync(CancellationToken cancellationToken = default) => host.StartAsync(cancellationToken);

        public Task StopAsync(CancellationToken cancellationToken = default) => host.StopAsync(cancellationToken);

        public void Dispose()
        {
            disposed();
            host.Dispose();
        }
    }
}
