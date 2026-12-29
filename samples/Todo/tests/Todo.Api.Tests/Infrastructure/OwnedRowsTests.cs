using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Todo.Api.Tests.Infrastructure;

[Collection(ApiHost.Name)]
public sealed class OwnedRowsTests(ApiFixture fixture)
{
    [Fact]
    public async Task AnotherCallersRowAnswersExactlyLikeAMissingOne()
    {
        var (list, _) = await AliceListWithItemAsync();
        using var bob = fixture.As("bob");

        using var foreign = await bob.GetAsync(new Uri($"/lists/{list}", UriKind.Relative), TestContext.Current.CancellationToken);
        using var missing = await bob.GetAsync(new Uri($"/lists/{Guid.CreateVersion7()}", UriKind.Relative), TestContext.Current.CancellationToken);
        var foreignBody = await foreign.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var missingBody = await missing.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(missing.StatusCode, foreign.StatusCode);
        Assert.Equal(missing.Content.Headers.ContentType?.MediaType, foreign.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Without(missingBody, "traceId"), Without(foreignBody, "traceId"));
    }

    [Fact]
    public async Task TheGuardRefusesAnItemUnderAnotherCallersList()
    {
        var (list, _) = await AliceListWithItemAsync();
        using var asBob = await ScopeAsync("bob");
        var context = Context(asBob);

        context.TodoItems.Add(new TodoItem(Guid.CreateVersion7(), list, "Intrude", IsComplete: false, DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<OwnedRowNotFoundException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));
        var items = await context.TodoItems.AcrossOwners().CountAsync(i => i.ListId == list, TestContext.Current.CancellationToken);

        Assert.Equal(1, items);
    }

    private static AppDbContext Context(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private static Dictionary<string, string> Without(JsonElement body, string property) =>
        body.EnumerateObject()
            .Where(p => !string.Equals(p.Name, property, StringComparison.Ordinal))
            .ToDictionary(p => p.Name, p => p.Value.GetRawText(), StringComparer.Ordinal);

    private async Task<(Guid List, Guid Item)> AliceListWithItemAsync()
    {
        using var alice = fixture.As("alice");
        using var bob = fixture.As("bob");
        var list = await alice.CreateListAsync("Alice's, owned");
        var item = await alice.AddItemAsync(list.Id, "Hers");
        using var provisioned = await bob.GetAsync(new Uri("/me", UriKind.Relative), TestContext.Current.CancellationToken);
        provisioned.EnsureSuccessStatusCode();
        return (list.Id, item.Id);
    }

    private async Task<IServiceScope> ScopeAsync(string subject)
    {
        var id = await UserIdAsync(subject);
        var scope = fixture.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<CallerScope>().Enter(id);
        return scope;
    }

    private async Task<Guid> UserIdAsync(string subject)
    {
        using var client = fixture.As(subject);
        using var provisioned = await client.GetAsync(new Uri("/me", UriKind.Relative), TestContext.Current.CancellationToken);
        provisioned.EnsureSuccessStatusCode();
        using var scope = fixture.Services.CreateScope();
        return await Context(scope).Users.Where(u => u.Subject == subject).Select(u => u.Id).SingleAsync(TestContext.Current.CancellationToken);
    }
}
