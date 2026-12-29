using Microsoft.EntityFrameworkCore;

namespace BdeDev.Ownership.Tests.Infrastructure;

public sealed class LedgerContext(DbContextOptions<LedgerContext> options, CallerScope caller) : DbContext(options), IOwnershipContext
{
    public const string ArchivedFilter = "Archived";

    public Guid? CallerId => caller.Id;

    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<Milestone> Milestones => Set<Milestone>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>();
        modelBuilder.Entity<Project>().HasOne<Account>().WithMany().HasForeignKey(p => p.AccountId);
        modelBuilder.Entity<Milestone>().HasOne<Project>().WithMany().HasForeignKey(m => m.ProjectId);
        modelBuilder.Entity<Milestone>().HasQueryFilter(ArchivedFilter, m => !m.Archived);
        modelBuilder.ApplyOwnership(this);
    }
}
