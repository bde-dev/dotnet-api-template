using FluentValidation;
using Microsoft.AspNetCore.Http;

namespace BdeDev.Api;

/// <summary>
/// Runs the endpoint's FluentValidation validator over its <typeparamref name="TRequest"/> argument
/// before the handler, and answers a failure with 400 problem+json carrying one <c>errors</c> entry per field.
/// An endpoint whose arguments hold no <typeparamref name="TRequest"/> passes straight to the handler.
/// </summary>
/// <typeparam name="TRequest">The request record the endpoint binds.</typeparam>
/// <param name="validator">The validator registered for <typeparamref name="TRequest"/>.</param>
public sealed class ValidationFilter<TRequest>(IValidator<TRequest> validator) : IEndpointFilter
    where TRequest : class
{
    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var request = context.Arguments.OfType<TRequest>().FirstOrDefault();
        if (request is null)
        {
            return await next(context);
        }

        var result = await validator.ValidateAsync(request, context.HttpContext.RequestAborted);
        return result.IsValid
            ? await next(context)
            : TypedResults.ValidationProblem(result.ToDictionary());
    }
}
