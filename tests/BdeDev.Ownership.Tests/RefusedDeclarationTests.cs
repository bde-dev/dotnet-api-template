using Microsoft.EntityFrameworkCore;

namespace BdeDev.Ownership.Tests;

[Collection(Database.Name)]
public sealed class RefusedDeclarationTests(PostgresDatabase database)
{
    [Fact]
    public void AnOwnedEntityThatNamesNoOwnerFailsTheModel()
    {
        using var context = new OrphanContext(Options<OrphanContext>());

        var error = Assert.Throws<InvalidOperationException>(() => context.Model);

        Assert.Contains($"{nameof(Orphan)} is {nameof(IOwned)} but declares no owner", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwnershipLoopFailsTheModel()
    {
        using var context = new LoopContext(Options<LoopContext>());

        var error = Assert.Throws<InvalidOperationException>(() => context.Model);

        Assert.Contains("loops back on itself", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AParentWithoutAForeignKeyFailsTheModel()
    {
        using var context = new UnlinkedContext(Options<UnlinkedContext>());

        var error = Assert.Throws<InvalidOperationException>(() => context.Model);

        Assert.Contains("needs exactly one foreign key to it; it has 0", error.Message, StringComparison.Ordinal);
    }

    private DbContextOptions<TContext> Options<TContext>()
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>().UseNpgsql(database.ConnectionString).Options;

    private sealed record Orphan(Guid Id) : IOwned;

    private sealed record Root(Guid Id, Guid OwnerId) : IOwnedByCaller;

    private sealed record Loose(Guid Id, Guid RootId) : IOwnedThrough<Root>;

    private sealed record Left(Guid Id, Guid RightId) : IOwnedThrough<Right>;

    private sealed record Right(Guid Id, Guid LeftId) : IOwnedThrough<Left>;

    private sealed class OrphanContext(DbContextOptions<OrphanContext> options) : DbContext(options), IOwnershipContext
    {
        public Guid? CallerId => null;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Orphan>();
            modelBuilder.ApplyOwnership(this);
        }
    }

    private sealed class LoopContext(DbContextOptions<LoopContext> options) : DbContext(options), IOwnershipContext
    {
        public Guid? CallerId => null;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Left>().HasOne<Right>().WithMany().HasForeignKey(l => l.RightId);
            modelBuilder.Entity<Right>().HasOne<Left>().WithMany().HasForeignKey(r => r.LeftId);
            modelBuilder.ApplyOwnership(this);
        }
    }

    private sealed class UnlinkedContext(DbContextOptions<UnlinkedContext> options) : DbContext(options), IOwnershipContext
    {
        public Guid? CallerId => null;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Root>();
            modelBuilder.Entity<Loose>();
            modelBuilder.ApplyOwnership(this);
        }
    }
}
