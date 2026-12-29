using Wolverine.Attributes;

namespace Todo.Contracts.Lists;

[MessageIdentity("lists.item-completed")]
public sealed record ItemCompleted(Guid ListId, Guid ItemId);
