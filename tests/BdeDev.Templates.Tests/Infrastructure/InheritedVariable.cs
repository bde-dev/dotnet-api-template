namespace BdeDev.Templates.Tests.Infrastructure;

internal sealed class InheritedVariable : IDisposable
{
    private readonly string _name;
    private readonly string? _saved;

    public InheritedVariable(string name, string value)
    {
        _name = name;
        _saved = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose() => Environment.SetEnvironmentVariable(_name, _saved);
}
