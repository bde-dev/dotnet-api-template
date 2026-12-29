namespace BdeDev.Templates.Tests.Infrastructure;

internal class DotNetCommand : TestCommand
{
    public DotNetCommand(TimeSpan timeout, params ReadOnlySpan<string> args)
        : base(WellKnownPaths.DotNetExePath, timeout)
    {
        foreach (var arg in args)
        {
            Arguments.Add(arg);
        }
    }
}
