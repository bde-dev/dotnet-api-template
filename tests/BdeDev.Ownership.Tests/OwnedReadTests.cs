using Microsoft.EntityFrameworkCore;

namespace BdeDev.Ownership.Tests;

[Collection(Database.Name)]
public sealed class OwnedReadTests(PostgresDatabase database)
{
    [Fact]
    public async Task EachCallerSeesOnlyTheirOwnRowsTwoParentsDeep()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());
        var bob = await database.SeedChainAsync(Guid.CreateVersion7());
        Guid[] milestones = [alice.Milestone.Id, bob.Milestone.Id];

        await using var asAlice = database.LedgerAs(alice.Account.OwnerId);
        await using var asBob = database.LedgerAs(bob.Account.OwnerId);
        var seenByAlice = await asAlice.Milestones.Where(m => milestones.Contains(m.Id)).Select(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);
        var seenByBob = await asBob.Milestones.Where(m => milestones.Contains(m.Id)).Select(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal([alice.Milestone.Id], seenByAlice);
        Assert.Equal([bob.Milestone.Id], seenByBob);
    }

    [Fact]
    public async Task AnotherCallersRowIsAbsentAtEveryLevel()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());

        await using var asBob = database.LedgerAs(Guid.CreateVersion7());
        var account = await asBob.Accounts.FindAsync([alice.Account.Id], TestContext.Current.CancellationToken);
        var project = await asBob.Projects.SingleOrDefaultAsync(p => p.Id == alice.Project.Id, TestContext.Current.CancellationToken);
        var milestone = await asBob.Milestones.SingleOrDefaultAsync(m => m.Id == alice.Milestone.Id, TestContext.Current.CancellationToken);

        Assert.Null(account);
        Assert.Null(project);
        Assert.Null(milestone);
    }

    [Fact]
    public async Task NoCallerSeesNoOwnedRows()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());

        await using var asNobody = database.LedgerAs(callerId: null);
        var accounts = await asNobody.Accounts.CountAsync(a => a.Id == alice.Account.Id, TestContext.Current.CancellationToken);
        var projects = await asNobody.Projects.CountAsync(p => p.Id == alice.Project.Id, TestContext.Current.CancellationToken);
        var milestones = await asNobody.Milestones.CountAsync(m => m.Id == alice.Milestone.Id, TestContext.Current.CancellationToken);

        Assert.Null(asNobody.CallerId);
        Assert.Equal(0, accounts);
        Assert.Equal(0, projects);
        Assert.Equal(0, milestones);
    }

    [Fact]
    public async Task AcrossOwnersReadsEveryOwnersRows()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());
        var bob = await database.SeedChainAsync(Guid.CreateVersion7());
        Guid[] milestones = [alice.Milestone.Id, bob.Milestone.Id];

        await using var asNobody = database.LedgerAs(callerId: null);
        await using var asAlice = database.LedgerAs(alice.Account.OwnerId);
        var byNobody = await asNobody.Milestones.AcrossOwners().CountAsync(m => milestones.Contains(m.Id), TestContext.Current.CancellationToken);
        var byAlice = await asAlice.Milestones.AcrossOwners().CountAsync(m => milestones.Contains(m.Id), TestContext.Current.CancellationToken);

        Assert.Equal(2, byNobody);
        Assert.Equal(2, byAlice);
    }

    [Fact]
    public async Task AcrossOwnersLeavesEveryOtherFilterInPlace()
    {
        var owner = Guid.CreateVersion7();
        var alice = await database.SeedChainAsync(owner);
        await using var asAlice = database.LedgerAs(owner);
        asAlice.Milestones.Add(new Milestone(Guid.CreateVersion7(), alice.Project.Id, Archived: true));
        var saved = await asAlice.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var asNobody = database.LedgerAs(callerId: null);
        var across = await asNobody.Milestones.AcrossOwners().Where(m => m.ProjectId == alice.Project.Id).Select(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, saved);
        Assert.Equal([alice.Milestone.Id], across);
    }

    [Fact]
    public async Task AnAcrossOwnersReadLeavesNoOtherCallersRowForFind()
    {
        var alice = await database.SeedChainAsync(Guid.CreateVersion7());
        var bob = await database.SeedChainAsync(Guid.CreateVersion7());

        await using var asAlice = database.LedgerAs(alice.Account.OwnerId);
        var read = await asAlice.Milestones.AcrossOwners().SingleAsync(m => m.Id == bob.Milestone.Id, TestContext.Current.CancellationToken);
        var found = asAlice.Milestones.Find(bob.Milestone.Id);
        var foundAsync = await asAlice.Milestones.FindAsync([bob.Milestone.Id], TestContext.Current.CancellationToken);

        Assert.Equal(bob.Milestone.Id, read.Id);
        Assert.Null(found);
        Assert.Null(foundAsync);
        Assert.Empty(asAlice.ChangeTracker.Entries());
    }
}
