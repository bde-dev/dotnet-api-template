using System.Net;

namespace Todo.Api.Tests.Features.Items;

[Collection(ApiHost.Name)]
public sealed class ItemsTests(ApiFixture fixture)
{
    [Fact]
    public async Task AddReturnsCreatedPointingAtTheList()
    {
        using var client = fixture.As("alice");
        var list = await client.CreateListAsync("Groceries");

        using var response = await client.PostAsJsonAsync(new Uri($"/lists/{list.Id}/items", UriKind.Relative), new AddItem.Request("Milk"), TestContext.Current.CancellationToken);
        var fetched = await client.GetFromJsonAsync<GetList.Response>(new Uri($"/lists/{list.Id}", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/lists/{list.Id}", response.Headers.Location?.AbsolutePath);
        Assert.Contains(fetched!.Items, i => string.Equals(i.Title, "Milk", StringComparison.Ordinal) && !i.IsComplete);
    }

    [Fact]
    public async Task AddWithEmptyTitleReturnsValidationProblem()
    {
        using var client = fixture.As("alice");
        var list = await client.CreateListAsync("Groceries");

        using var response = await client.PostAsJsonAsync(new Uri($"/lists/{list.Id}/items", UriKind.Relative), new AddItem.Request(""), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task CompleteIsIdempotent()
    {
        using var client = fixture.As("alice");
        var list = await client.CreateListAsync("Groceries");
        var item = await client.AddItemAsync(list.Id, "Eggs");
        var complete = new Uri($"/lists/{list.Id}/items/{item.Id}/complete", UriKind.Relative);

        using var first = await client.PutAsync(complete, content: null, TestContext.Current.CancellationToken);
        using var second = await client.PutAsync(complete, content: null, TestContext.Current.CancellationToken);
        var fetched = await client.GetFromJsonAsync<GetList.Response>(new Uri($"/lists/{list.Id}", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.True(fetched!.Items.Single(i => i.Id == item.Id).IsComplete);
    }
}
