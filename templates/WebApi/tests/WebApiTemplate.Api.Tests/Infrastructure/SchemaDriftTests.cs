using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace WebApiTemplate.Api.Tests.Infrastructure;

[Collection(ApiHost.Name)]
public sealed class SchemaDriftTests(ApiFixture fixture)
{
    [Fact]
    public async Task EveryMappedEntityLoadsAgainstTheMigratedSchema()
    {
        using var scope = fixture.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var load = typeof(SchemaDriftTests).GetMethod(nameof(LoadOne), BindingFlags.NonPublic | BindingFlags.Static)!;

        var failures = new List<string>();
        foreach (var entityType in context.Model.GetEntityTypes())
        {
            try
            {
                await (Task)load.MakeGenericMethod(entityType.ClrType).Invoke(null, [context])!;
            }
            catch (TargetInvocationException exception) when (exception.InnerException is { } inner)
            {
                failures.Add($"{entityType.ClrType.Name}: {inner.Message}");
            }
        }

        Assert.Empty(failures);
    }

    private static Task<List<TEntity>> LoadOne<TEntity>(DbContext context)
        where TEntity : class =>
        context.Set<TEntity>().AsNoTracking().Take(1).ToListAsync(TestContext.Current.CancellationToken);
}
