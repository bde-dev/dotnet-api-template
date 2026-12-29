using System.Diagnostics;
using System.Globalization;

namespace BdeDev.Templates.Tests;

public sealed class TestCommandTests(ITestOutputHelper outputHelper)
{
    private static readonly TimeSpan _shortTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _reapWindow = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task ACommandPastItsTimeoutTakesItsWholeProcessTreeWithIt()
    {
        var marker = string.Create(CultureInfo.InvariantCulture, $"86400.{Environment.ProcessId}{Stopwatch.GetTimestamp() % 1_000_000:D6}");
        var command = new TestCommand("sh", _shortTimeout);
        command.Arguments.Add("-c");
        command.Arguments.Add($"sleep {marker} & sleep {marker} & wait");

        var timedOut = await Assert.ThrowsAsync<TimeoutException>(() => command.ExecuteAsync(outputHelper, TestContext.Current.CancellationToken));
        Assert.Contains("process tree was killed", timedOut.Message, StringComparison.Ordinal);

        var deadline = Stopwatch.GetTimestamp() + (long)(_reapWindow.TotalSeconds * Stopwatch.Frequency);
        var survivors = ProcessesNaming(marker);
        while (survivors.Length > 0 && Stopwatch.GetTimestamp() < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
            survivors = ProcessesNaming(marker);
        }

        Assert.Empty(survivors);
    }

    [Fact]
    public void EveryCommandRunsOnTheTestHostsDotnetWithNodeReuseOffAndNoFeedToken()
    {
        var command = new TestCommand("bash", _shortTimeout);

        Assert.Equal("1", command.EnvironmentVariables["MSBUILDDISABLENODEREUSE"]);
        Assert.Equal("false", command.EnvironmentVariables["UseSharedCompilation"]);
        Assert.Equal(WellKnownPaths.DotNetRoot, command.EnvironmentVariables["DOTNET_ROOT"]);
        Assert.StartsWith(WellKnownPaths.DotNetRoot + Path.PathSeparator, command.EnvironmentVariables["PATH"], StringComparison.Ordinal);
        Assert.Null(command.EnvironmentVariables["GITHUB_TOKEN"]);
    }

    private static string[] ProcessesNaming(string marker) =>
    [
        .. Directory.EnumerateDirectories("/proc")
            .Where(folder => int.TryParse(Path.GetFileName(folder), NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .Select(folder => (Pid: Path.GetFileName(folder), CommandLine: ReadCommandLine(folder)))
            .Where(process => process.CommandLine.Contains(marker, StringComparison.Ordinal))
            .Select(process => $"{process.Pid}: {process.CommandLine}"),
    ];

    private static string ReadCommandLine(string processFolder)
    {
        try
        {
            return File.ReadAllText(Path.Combine(processFolder, "cmdline")).Replace('\0', ' ');
        }
        catch (IOException)
        {
            return string.Empty;
        }
        catch (UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }
}
