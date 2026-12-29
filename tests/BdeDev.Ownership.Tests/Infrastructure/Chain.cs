namespace BdeDev.Ownership.Tests.Infrastructure;

public sealed record Chain(Account Account, Project Project, Milestone Milestone)
{
    public static Chain For(Guid owner)
    {
        var account = new Account(Guid.CreateVersion7(), owner);
        var project = new Project(Guid.CreateVersion7(), account.Id);
        return new Chain(account, project, new Milestone(Guid.CreateVersion7(), project.Id, Archived: false));
    }
}
