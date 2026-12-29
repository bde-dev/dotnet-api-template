using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BdeDev.Ownership.Tests.Infrastructure;

public sealed class BetweenCheckAndWrite(Action interleave) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        interleave();
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        interleave();
        return ValueTask.FromResult(result);
    }
}
