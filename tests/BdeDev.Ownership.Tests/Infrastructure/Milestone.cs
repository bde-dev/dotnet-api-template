namespace BdeDev.Ownership.Tests.Infrastructure;

public sealed record Milestone(Guid Id, Guid ProjectId, bool Archived) : IOwnedThrough<Project>;
