using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BdeDev.Testing;

internal sealed class HostTheAppStops : IHost
{
    private readonly IHost _host;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly TimeSpan _timeout;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HostTheAppStops(IHost host, TimeSpan timeout)
    {
        _host = host;
        _timeout = timeout;
        _lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        _lifetime.ApplicationStopped.Register(() => _stopped.TrySetResult());
    }

    public IServiceProvider Services => _host.Services;

    public Task StartAsync(CancellationToken cancellationToken = default) => _host.StartAsync(cancellationToken);

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        _lifetime.StopApplication();
        try
        {
            await _stopped.Task.WaitAsync(_timeout, cancellationToken);
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException(
                $"The app under test did not stop within {_timeout}. It was asked to stop and is left to do so itself, so either a hosted service is still stopping or the app never waits for its shutdown, as app.Run() does.",
                exception);
        }
    }

    public void Dispose() => _host.Dispose();
}
