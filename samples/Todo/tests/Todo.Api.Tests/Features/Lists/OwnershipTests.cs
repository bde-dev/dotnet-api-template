using System.Net;

namespace Todo.Api.Tests.Features.Lists;

[Collection(ApiHost.Name)]
public sealed class OwnershipTests(ApiFixture fixture)
{
    [Fact]
    public async Task AnotherCallersListIsNotFound()
    {
        using var alice = fixture.As("alice");
        using var bob = fixture.As("bob");
        var created = await alice.CreateListAsync("Alice's list");
        var list = new Uri($"/lists/{created.Id}", UriKind.Relative);

        using var read = await bob.GetAsync(list, TestContext.Current.CancellationToken);
        var bobsLists = await bob.GetFromJsonAsync<List<ListLists.Response>>(new Uri("/lists", UriKind.Relative), TestContext.Current.CancellationToken);
        using var added = await bob.PostAsJsonAsync(new Uri($"/lists/{created.Id}/items", UriKind.Relative), new AddItem.Request("Intrude"), TestContext.Current.CancellationToken);
        using var deleted = await bob.DeleteAsync(list, TestContext.Current.CancellationToken);
        using var stillThere = await alice.GetAsync(list, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal("application/problem+json", read.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(bobsLists!, l => l.Id == created.Id);
        Assert.Equal(HttpStatusCode.NotFound, added.StatusCode);
        Assert.Equal("application/problem+json", added.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.OK, stillThere.StatusCode);
    }

    [Fact]
    public async Task AnotherCallersItemCannotBeCompleted()
    {
        using var alice = fixture.As("alice");
        using var bob = fixture.As("bob");
        var created = await alice.CreateListAsync("Alice's list");
        var item = await alice.AddItemAsync(created.Id, "Hers");
        var complete = new Uri($"/lists/{created.Id}/items/{item.Id}/complete", UriKind.Relative);

        using var byBob = await bob.PutAsync(complete, content: null, TestContext.Current.CancellationToken);
        using var byAlice = await alice.PutAsync(complete, content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, byBob.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, byAlice.StatusCode);
    }
}
