using Microsoft.EntityFrameworkCore;

namespace BdeDev.Ownership.Tests;

[Collection(Database.Name)]
public sealed class ConcurrentMoveTests(PostgresDatabase database)
{
    [Fact]
    public async Task AnUpdateWhoseRowMovesToAnotherOwnerBeforeTheWriteChangesNothing()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());
        var bob = await database.SeedChainAsync(Guid.CreateVersion7());
        await using var asAlice = database.LedgerAs(alice.Account.OwnerId, new BetweenCheckAndWrite(() => MoveMilestone(alice.Milestone.Id, bob.Project.Id)));

        asAlice.Milestones.Update(alice.Milestone with { Archived = true });

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => asAlice.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(bob.Project.Id, (await UnarchivedAsync(alice.Milestone.Id))?.ProjectId);
    }

    [Fact]
    public async Task ADeleteWhoseRowMovesToAnotherOwnerBeforeTheWriteChangesNothing()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());
        var bob = await database.SeedChainAsync(Guid.CreateVersion7());
        await using var asAlice = database.LedgerAs(alice.Account.OwnerId, new BetweenCheckAndWrite(() => MoveMilestone(alice.Milestone.Id, bob.Project.Id)));

        asAlice.Milestones.Remove(alice.Milestone);

        Assert.Throws<DbUpdateConcurrencyException>(() => asAlice.SaveChanges());
        Assert.Equal(bob.Project.Id, (await UnarchivedAsync(alice.Milestone.Id))?.ProjectId);
    }

    private void MoveMilestone(Guid milestone, Guid project)
    {
        using var mover = database.LedgerAs(callerId: null);
        mover.Milestones.AcrossOwners().Where(m => m.Id == milestone).ExecuteUpdate(s => s.SetProperty(m => m.ProjectId, project));
    }


    private async Task<Milestone?> UnarchivedAsync(Guid milestone)
    {
        await using var asNobody = database.LedgerAs(callerId: null);
        return await asNobody.Milestones.AcrossOwners().SingleOrDefaultAsync(m => m.Id == milestone, TestContext.Current.CancellationToken);
    }
}
