namespace Todo.Api.Features.Items;

public sealed partial class ItemCompletedHandler(ILogger<ItemCompletedHandler> logger)
{
    public const string Queue = "lists";

    public void Handle(ItemCompleted message) => LogCompleted(logger, message.ItemId, message.ListId);

    [LoggerMessage(LogLevel.Information, "Item {ItemId} in list {ListId} completed")]
    private static partial void LogCompleted(ILogger logger, Guid itemId, Guid listId);
}
