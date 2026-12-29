using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace BdeDev.Ownership;

/// <summary>
/// Answers <see cref="OwnedRowNotFoundException"/> with the same 404 problem+json a missing row
/// gets, through the app's <see cref="IProblemDetailsService"/>. Register it with
/// <c>AddExceptionHandler</c> next to <c>AddProblemDetails</c>; every other exception passes on.
/// </summary>
/// <param name="problems">The app's problem details writer.</param>
public sealed class OwnedRowNotFoundHandler(IProblemDetailsService problems) : IExceptionHandler
{
    /// <inheritdoc />
    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (exception is not OwnedRowNotFoundException)
        {
            return ValueTask.FromResult(false);
        }

        httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
        return problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Status = StatusCodes.Status404NotFound },
        });
    }
}
