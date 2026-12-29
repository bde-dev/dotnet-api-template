
namespace WebApiTemplate.Api.Endpoints;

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
#if jwt
        app.MapEndpoint<GetCaller>();
#endif
        app.MapGroup("/todos")
            .WithTags("Todos")
            .MapEndpoint<CreateTodo>()
            .MapEndpoint<GetTodo>()
            .MapEndpoint<ListTodos>()
            .MapEndpoint<CompleteTodo>();
    }
}
