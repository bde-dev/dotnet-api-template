using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace BdeDev.Api;

internal sealed partial class SharedReadiness(HealthCheckService checks, IReadOnlyList<string> names, TimeProvider clock, ILogger logger)
{
    private static readonly TimeSpan _sharedFor = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _deadline = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _givenUpAfter = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private Run? _run;

    public async Task AnswerAsync(HttpContext context)
    {
        var status = await CurrentRun().Status.WaitAsync(context.RequestAborted);
        context.Response.StatusCode = status is HealthStatus.Unhealthy ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status200OK;
        context.Response.ContentType = "text/plain";
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsync(status.ToString(), context.RequestAborted);
    }

    private Run CurrentRun()
    {
        lock (_gate)
        {
            if (_run is { Status.IsCompleted: false })
            {
                return _run;
            }

            string[] hanging = [.. _run?.StillRunning ?? []];
            if (_run is not null && clock.GetElapsedTime(_run.StartedAt) < (hanging.Length > 0 ? _givenUpAfter : _sharedFor))
            {
                return _run;
            }

            if (hanging.Length > 0)
            {
                LogGivenUp(logger, string.Join(", ", hanging), _givenUpAfter.TotalSeconds);
            }

            return _run = Start();
        }
    }

    private Run Start()
    {
        var startedAt = clock.GetTimestamp();
        var deadline = new CancellationTokenSource(_deadline, clock);
        Check[] checking = [.. names.Select(name => new Check(name, Task.Run(() => checks.CheckHealthAsync(check => string.Equals(check.Name, name, StringComparison.OrdinalIgnoreCase), deadline.Token))))];
        return new Run(startedAt, checking, WithinDeadlineAsync(checking, deadline));
    }

    private static async Task<HealthStatus> WithinDeadlineAsync(Check[] checking, CancellationTokenSource deadline)
    {
        using (deadline)
        {
            try
            {
                var reports = await Task.WhenAll(checking.Select(check => check.Report)).WaitAsync(deadline.Token);
                return reports.Select(report => report.Status).DefaultIfEmpty(HealthStatus.Healthy).Min();
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                return HealthStatus.Unhealthy;
            }
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Gave up on the readiness check {Checks}, still running after {Seconds} seconds, and started it again. A check that honours its cancellation token ends at its deadline instead.")]
    private static partial void LogGivenUp(ILogger logger, string checks, double seconds);

    private sealed record Check(string Name, Task<HealthReport> Report);

    private sealed record Run(long StartedAt, Check[] Checking, Task<HealthStatus> Status)
    {
        public IEnumerable<string> StillRunning => Checking.Where(check => !check.Report.IsCompleted).Select(check => check.Name);
    }
}
