using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BdeDev.Api;

internal sealed class SharedReadiness(HealthCheckService checks)
{
    private static readonly TimeSpan _sharedFor = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _longestRun = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private Task<HealthStatus>? _run;
    private long _startedAt;

    public async Task AnswerAsync(HttpContext context)
    {
        var status = await CurrentRun().WaitAsync(context.RequestAborted);
        context.Response.StatusCode = status is HealthStatus.Unhealthy ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status200OK;
        context.Response.ContentType = "text/plain";
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsync(status.ToString(), context.RequestAborted);
    }

    private Task<HealthStatus> CurrentRun()
    {
        lock (_gate)
        {
            if (_run is null || (_run.IsCompleted && Stopwatch.GetElapsedTime(_startedAt) >= _sharedFor))
            {
                _startedAt = Stopwatch.GetTimestamp();
                _run = Task.Run(RunAsync);
            }

            return _run;
        }
    }

    private async Task<HealthStatus> RunAsync()
    {
        using var deadline = new CancellationTokenSource(_longestRun);
        try
        {
            var report = await checks.CheckHealthAsync(check => check.Tags.Contains(Health.ReadyTag), deadline.Token).WaitAsync(deadline.Token);
            return report.Status;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return HealthStatus.Unhealthy;
        }
    }
}
