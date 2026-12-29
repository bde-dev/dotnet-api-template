using Microsoft.EntityFrameworkCore;

namespace BdeDev.Ownership.Tests;

[Collection(Database.Name)]
public sealed class OwnershipGuardTests(PostgresDatabase database)
{
    [Fact]
    public async Task ARowUnderAnotherCallersGrandparentIsRefused()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());
        await using var asBob = database.LedgerAs(Guid.CreateVersion7());

        asBob.Milestones.Add(new Milestone(Guid.CreateVersion7(), alice.Project.Id, Archived: false));

        await Assert.ThrowsAsync<OwnedRowNotFoundException>(() => asBob.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await MilestonesUnderAsync(alice.Project.Id));
    }

    [Fact]
    public async Task ARowUnderAnotherCallersGrandparentIsRefusedBySynchronousSave()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());
        await using var asBob = database.LedgerAs(Guid.CreateVersion7());

        asBob.Milestones.Add(new Milestone(Guid.CreateVersion7(), alice.Project.Id, Archived: false));

        Assert.Throws<OwnedRowNotFoundException>(() => asBob.SaveChanges());
        Assert.Equal(1, await MilestonesUnderAsync(alice.Project.Id));
    }

    [Fact]
    public async Task ARowOwnedBySomeoneElseIsRefused()
    {
        await using var asBob = database.LedgerAs(Guid.CreateVersion7());

        asBob.Accounts.Add(new Account(Guid.CreateVersion7(), Guid.CreateVersion7()));

        await Assert.ThrowsAsync<OwnedRowNotFoundException>(() => asBob.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NoCallerSavesNoOwnedRow()
    {
        await using var asNobody = database.LedgerAs(callerId: null);

        asNobody.Accounts.Add(new Account(Guid.CreateVersion7(), Guid.CreateVersion7()));

        await Assert.ThrowsAsync<OwnedRowNotFoundException>(() => asNobody.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeletingAnotherCallersRowIsRefused()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());
        await using var asBob = database.LedgerAs(Guid.CreateVersion7());

        asBob.Milestones.Remove(alice.Milestone);

        await Assert.ThrowsAsync<OwnedRowNotFoundException>(() => asBob.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await MilestonesUnderAsync(alice.Project.Id));
    }

    [Fact]
    public async Task ChangingAnotherCallersRowIsRefused()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());
        await using var asBob = database.LedgerAs(Guid.CreateVersion7());

        asBob.Milestones.Update(alice.Milestone with { Archived = true });

        await Assert.ThrowsAsync<OwnedRowNotFoundException>(() => asBob.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await MilestonesUnderAsync(alice.Project.Id));
    }

    [Fact]
    public async Task MovingAnOwnRowUnderAnotherCallersParentIsRefused()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());
        var bob = await database.SeedChainAsync(Guid.CreateVersion7());
        await using var asBob = database.LedgerAs(bob.Account.OwnerId);

        asBob.Milestones.Update(bob.Milestone with { ProjectId = alice.Project.Id });

        await Assert.ThrowsAsync<OwnedRowNotFoundException>(() => asBob.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await MilestonesUnderAsync(alice.Project.Id));
    }

    [Fact]
    public async Task ChangingAnOwnRowIsAllowed()
    {
        var bob = await database.SeedChainAsync(Guid.CreateVersion7());
        await using var asBob = database.LedgerAs(bob.Account.OwnerId);

        asBob.Milestones.Update(bob.Milestone with { Archived = true });
        var saved = await asBob.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, saved);
        Assert.Equal(0, await MilestonesUnderAsync(bob.Project.Id));
    }

    private async Task<int> MilestonesUnderAsync(Guid projectId)
    {
        await using var asNobody = database.LedgerAs(callerId: null);
        return await asNobody.Milestones.AcrossOwners().CountAsync(m => m.ProjectId == projectId, TestContext.Current.CancellationToken);
    }
}
