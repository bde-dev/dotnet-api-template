using Microsoft.AspNetCore.Http.HttpResults;

namespace WebApiTemplate.Api.Features.Caller;

public sealed class GetCaller : IEndpoint
{
    public sealed record Response(string Subject);

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/me", Handle)
            .WithName("GetCaller")
            .WithSummary("The caller's subject")
            .WithTags("Caller");

    private static Ok<Response> Handle(CurrentUser user) => TypedResults.Ok(new Response(user.Subject));
}
