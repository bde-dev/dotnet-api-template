using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BdeDev.Discord.Tests.Infrastructure;

internal sealed class LoggingThatFailsOnce(ILoggerFactory loggers, string category, string message) : ILoggerFactory
{
    private int _failed;

    public static void Add(IServiceCollection services, string category, string message)
    {
        var configured = services.Last(service => service.ServiceType == typeof(ILoggerFactory)).ImplementationFactory
            ?? throw new InvalidOperationException("The host's logger factory is not made by a factory, so it cannot be wrapped.");
        services.AddSingleton<ILoggerFactory>(provider => new LoggingThatFailsOnce((ILoggerFactory)configured(provider), category, message));
    }

    public void AddProvider(ILoggerProvider provider) => loggers.AddProvider(provider);

    public ILogger CreateLogger(string categoryName) =>
        string.Equals(categoryName, category, StringComparison.Ordinal) ? new Logger(this, loggers.CreateLogger(categoryName)) : loggers.CreateLogger(categoryName);

    public void Dispose() => loggers.Dispose();

    private sealed class Logger(LoggingThatFailsOnce factory, ILogger logger) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => logger.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logger.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel is LogLevel.Error && Interlocked.Exchange(ref factory._failed, 1) == 0)
            {
                throw new InvalidOperationException(factory.Message);
            }

            logger.Log(logLevel, eventId, state, exception, formatter);
        }
    }

    private string Message => message;
}
