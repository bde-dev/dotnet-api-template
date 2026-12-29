namespace WebApiTemplate.Api.Features.Todos;

public sealed partial class TodoCreatedHandler(ILogger<TodoCreatedHandler> logger)
{
    public const string Queue = "todos";

    public void Handle(TodoCreated message) => LogCreated(logger, message.Id);

    [LoggerMessage(LogLevel.Information, "Todo {TodoId} created")]
    private static partial void LogCreated(ILogger logger, Guid todoId);
}
