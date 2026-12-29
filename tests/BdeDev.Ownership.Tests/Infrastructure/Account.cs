namespace BdeDev.Ownership.Tests.Infrastructure;

public sealed record Account(Guid Id, Guid OwnerId) : IOwnedByCaller;
