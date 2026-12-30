using System.Diagnostics;
using System.Text;

namespace BdeDev.Templates.Tests.Infrastructure;

internal class TestCommand
{
    public TestCommand(string fileName, TimeSpan timeout)
    {
        FileName = fileName;
        Timeout = timeout;

        foreach (var key in Environment.GetEnvironmentVariables().Keys.OfType<string>())
        {
            if (key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase))
            {
                EnvironmentVariables[key] = null;
            }
        }

        EnvironmentVariables["MSBUILDDISABLENODEREUSE"] = "1";
        EnvironmentVariables["UseSharedCompilation"] = "false";
        EnvironmentVariables["DOTNET_ROOT"] = WellKnownPaths.DotNetRoot;
        EnvironmentVariables["PATH"] = WellKnownPaths.DotNetRoot + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        EnvironmentVariables["GITHUB_TOKEN"] = null;
    }

    public string FileName { get; }

    public TimeSpan Timeout { get; }

    public string? WorkingDirectory { get; private set; }

    public IList<string> Arguments { get; } = [];

    public IDictionary<string, string?> EnvironmentVariables { get; } = new Dictionary<string, string?>(StringComparer.Ordinal);

    public string Description => string.Join(' ', Arguments.Prepend(FileName));

    public TestCommand WithWorkingDirectory(string workingDirectory)
    {
        WorkingDirectory = workingDirectory;
        return this;
    }

    public TestCommand WithEnvironmentVariable(string name, string value)
    {
        EnvironmentVariables[name] = value;
        return this;
    }

    public TestCommand WithoutEnvironmentVariable(string name)
    {
        EnvironmentVariables[name] = null;
        return this;
    }

    public virtual async Task<TestCommandResult> ExecuteAsync(ITestOutputHelper outputHelper, CancellationToken cancellationToken)
    {
        var startInfo = CreateStartInfo();
        var standardOutput = new StringBuilder();
        var standardError = new StringBuilder();

        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += Collect(standardOutput);
        process.ErrorDataReceived += Collect(standardError);

        outputHelper.WriteLine($"Executing '{Description}' in working directory '{startInfo.WorkingDirectory}'");

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(Timeout);
        var startTimestamp = Stopwatch.GetTimestamp();

        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync(timeoutSource.Token);

            outputHelper.WriteLine($"Process ran for {Stopwatch.GetElapsedTime(startTimestamp)}.");
            return new TestCommandResult(standardOutput.ToString(), standardError.ToString(), process.ExitCode);
        }
        catch (OperationCanceledException timedOut) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"'{Description}' ran past its {Timeout} timeout, so its whole process tree was killed.", timedOut);
        }
        finally
        {
            if (!HasExited(process))
            {
                outputHelper.WriteLine($"The process has been running for {Stopwatch.GetElapsedTime(startTimestamp)}. Killing its process tree.");
                process.Kill(entireProcessTree: true);
            }
        }

        DataReceivedEventHandler Collect(StringBuilder builder) => (_, line) =>
        {
            if (line.Data is null)
            {
                return;
            }

            lock (builder)
            {
                builder.AppendLine(line.Data);
            }

            lock (outputHelper)
            {
                outputHelper.WriteLine(line.Data);
            }
        };
    }

    private ProcessStartInfo CreateStartInfo()
    {
        var startInfo = new ProcessStartInfo(FileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = WorkingDirectory ?? Environment.CurrentDirectory,
        };

        foreach (var argument in Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in EnvironmentVariables)
        {
            if (value is null)
            {
                startInfo.Environment.Remove(name);
            }
            else
            {
                startInfo.Environment[name] = value;
            }
        }

        return startInfo;
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
