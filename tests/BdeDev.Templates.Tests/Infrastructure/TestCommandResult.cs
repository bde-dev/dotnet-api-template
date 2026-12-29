namespace BdeDev.Templates.Tests.Infrastructure;

internal sealed record TestCommandResult(string StandardOutput, string StandardError, int ExitCode)
{
    public void AssertSucceeded(string testDescription)
    {
        var exitCode = ExitCode != 0 ? $"Command failed with non-zero exit code: {ExitCode}\n\n" : string.Empty;
        var standardOutput = string.IsNullOrWhiteSpace(StandardOutput) ? string.Empty : $">> Standard Output:\n{StandardOutput}\n";
        var standardError = string.IsNullOrWhiteSpace(StandardError) ? string.Empty : $">>> Standard Error:\n{StandardError}\n";

        Assert.True(
            ExitCode == 0 && string.IsNullOrWhiteSpace(StandardError),
            $"{testDescription}\n\n{exitCode}{standardOutput}{standardError}");
    }
}
