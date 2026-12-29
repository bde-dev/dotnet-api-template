using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace BdeDev.Ownership;

/// <summary>
/// Answers <see cref="OwnedRowNotFoundException"/> with the same 404 a missing row gets: problem+json
/// through the app's <see cref="IProblemDetailsService"/>, or the app's status code page when the
/// caller accepts no JSON. Register it with
/// <c>AddExceptionHandler</c> next to <c>AddProblemDetails</c>; every other exception passes on.
/// </summary>
/// <param name="problems">The app's problem details writer.</param>
/// <param name="statusCodePages">The app's status code pages, which answer a missing row the writer declines.</param>
public sealed class OwnedRowNotFoundHandler(IProblemDetailsService problems, IOptions<StatusCodePagesOptions> statusCodePages) : IExceptionHandler
{
    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (exception is not OwnedRowNotFoundException)
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
        var written = await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Status = StatusCodes.Status404NotFound },
        });
        if (!written)
        {
            var pages = statusCodePages.Value;
            await pages.HandleAsync(new StatusCodeContext(httpContext, pages, _ => Task.CompletedTask));
        }

        return true;
    }
}
