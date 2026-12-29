namespace BdeDev.Ownership.Tests.Infrastructure;

public sealed record Project(Guid Id, Guid AccountId) : IOwnedThrough<Account>;
