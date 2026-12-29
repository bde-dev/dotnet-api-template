using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Testcontainers.PostgreSql;

namespace BdeDev.Ownership.Tests.Infrastructure;

public sealed class PostgresDatabase : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var context = LedgerAs(callerId: null);
        await context.Database.EnsureCreatedAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public LedgerContext LedgerAs(Guid? callerId, params IInterceptor[] after)
    {
        var caller = new CallerScope();
        if (callerId is { } id)
        {
            caller.Enter(id);
        }

        var options = new DbContextOptionsBuilder<LedgerContext>()
            .UseNpgsql(ConnectionString)
            .AddInterceptors([new OwnershipGuard(), .. after])
            .Options;
        return new LedgerContext(options, caller);
    }

    public async Task<Chain> SeedChainAsync(Guid owner)
    {
        await using var context = LedgerAs(owner);
        var chain = Chain.For(owner);
        context.AddRange(chain.Account, chain.Project, chain.Milestone);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return chain;
    }
}
