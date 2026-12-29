
namespace Todo.Api.Endpoints;

public static class EndpointExtensions
{
    public static IEndpointRouteBuilder MapEndpoint<TEndpoint>(this IEndpointRouteBuilder app)
        where TEndpoint : IEndpoint
    {
        TEndpoint.Map(app);
        return app;
    }

    public static void MapEndpoints(this WebApplication app)
    {
        app.MapEndpoint<GetCaller>();
        app.MapGroup("/lists")
            .WithTags("Lists")
            .MapEndpoint<CreateList>()
            .MapEndpoint<GetList>()
            .MapEndpoint<ListLists>()
            .MapEndpoint<DeleteList>()
            .MapEndpoint<AddItem>()
            .MapEndpoint<CompleteItem>();
    }
}
