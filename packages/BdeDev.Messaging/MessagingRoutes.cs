using Wolverine;
using Wolverine.Postgresql;

namespace BdeDev.Messaging;

/// <summary>The app's own handlers and queues, declared once in <see cref="MessagingExtensions.AddMessaging"/>.</summary>
public sealed class MessagingRoutes
{
    private readonly List<Action<WolverineOptions>> _routes = [];

    /// <summary>Registers <typeparamref name="THandler"/>; a handler not declared here never runs.</summary>
    /// <typeparam name="THandler">A Wolverine message handler class.</typeparam>
    public MessagingRoutes Handler<THandler>()
    {
        _routes.Add(options => options.Discovery.IncludeType<THandler>());
        return this;
    }

    /// <summary>Sends every published <typeparamref name="TMessage"/> to the Postgres-backed <paramref name="queue"/>.</summary>
    /// <typeparam name="TMessage">A message record from the Contracts project.</typeparam>
    /// <param name="queue">The queue's name.</param>
    public MessagingRoutes PublishTo<TMessage>(string queue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queue);
        _routes.Add(options => options.PublishMessage<TMessage>().ToPostgresqlQueue(queue));
        return this;
    }

    /// <summary>Delivers what arrives on the Postgres-backed <paramref name="queue"/> to the registered handlers.</summary>
    /// <param name="queue">The queue's name.</param>
    public MessagingRoutes ListenTo(string queue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queue);
        _routes.Add(options => options.ListenToPostgresqlQueue(queue));
        return this;
    }

    internal void ApplyTo(WolverineOptions options)
    {
        foreach (var route in _routes)
        {
            route(options);
        }
    }
}
