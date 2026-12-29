using Microsoft.AspNetCore.Builder;
using Serilog;

namespace BdeDev.Observability;

/// <summary>The request log line every BdeDev service writes.</summary>
public static class RequestLoggingExtensions
{
    /// <summary>Writes one log event per HTTP request once its response completes, carrying the request's trace and span.</summary>
    /// <param name="app">The application's request pipeline.</param>
    public static IApplicationBuilder UseRequestLogging(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseSerilogRequestLogging();
    }
}
