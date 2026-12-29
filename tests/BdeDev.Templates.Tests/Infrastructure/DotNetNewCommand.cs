namespace BdeDev.Templates.Tests.Infrastructure;

internal sealed class DotNetNewCommand : DotNetCommand
{
    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(2);

    private bool _customHiveSpecified;

    public DotNetNewCommand(params ReadOnlySpan<string> args)
        : base(_timeout, ["new", .. args])
    {
    }

    public DotNetNewCommand WithCustomHive(string path)
    {
        Arguments.Add("--debug:custom-hive");
        Arguments.Add(path);
        _customHiveSpecified = true;
        return this;
    }

    public override Task<TestCommandResult> ExecuteAsync(ITestOutputHelper outputHelper, CancellationToken cancellationToken) =>
        _customHiveSpecified
            ? base.ExecuteAsync(outputHelper, cancellationToken)
            : throw new InvalidOperationException($"A {nameof(DotNetNewCommand)} installs and stamps only into a custom hive; call {nameof(WithCustomHive)}() first.");
}
