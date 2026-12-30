namespace BdeDev.Observability.Tests.Infrastructure;

public sealed class ProcessEnvironmentScope : IDisposable
{
    private readonly Dictionary<string, string?> _saved = [with(StringComparer.Ordinal)];

    public ProcessEnvironmentScope(IEnumerable<string> assignments)
    {
        foreach (var name in Environment.GetEnvironmentVariables().Keys.OfType<string>().Where(name => name.StartsWith("OTEL_", StringComparison.Ordinal)))
        {
            _saved.Add(name, Environment.GetEnvironmentVariable(name));
            Environment.SetEnvironmentVariable(name, value: null);
        }

        foreach (var assignment in assignments)
        {
            var separator = assignment.IndexOf('=', StringComparison.Ordinal);
            var name = assignment[..separator];
            _saved.TryAdd(name, Environment.GetEnvironmentVariable(name));
            Environment.SetEnvironmentVariable(name, assignment[(separator + 1)..]);
        }
    }

    public void Dispose()
    {
        foreach (var (name, value) in _saved)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }
}
