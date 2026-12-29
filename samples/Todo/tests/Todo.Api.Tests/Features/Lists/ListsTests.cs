using System.Net;
using Microsoft.AspNetCore.Mvc;

namespace Todo.Api.Tests.Features.Lists;

[Collection(ApiHost.Name)]
public sealed class ListsTests(ApiFixture fixture)
{
    private static readonly Uri _lists = new("/lists", UriKind.Relative);

    [Fact]
    public async Task CreateReturnsCreatedWithLocation()
    {
        using var client = fixture.As("alice");

        using var response = await client.PostAsJsonAsync(_lists, new CreateList.Request("Groceries"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CreateList.Response>(TestContext.Current.CancellationToken);
        Assert.NotNull(body);
        Assert.Equal($"/lists/{body.Id}", response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task CreateWithEmptyTitleReturnsValidationProblem()
    {
        using var client = fixture.As("alice");

        using var response = await client.PostAsJsonAsync(_lists, new CreateList.Request(""), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestContext.Current.CancellationToken);
        Assert.NotNull(problem);
        Assert.Contains("Title", problem.Errors.Keys, StringComparer.Ordinal);
    }

    [Fact]
    public async Task GetUnknownReturnsNotFoundProblem()
    {
        using var client = fixture.As("alice");

        using var response = await client.GetAsync(new Uri($"/lists/{Guid.CreateVersion7()}", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task ListContainsCreatedList()
    {
        using var client = fixture.As("alice");
        var created = await client.CreateListAsync("Books");

        var lists = await client.GetFromJsonAsync<List<ListLists.Response>>(_lists, TestContext.Current.CancellationToken);

        Assert.NotNull(lists);
        Assert.Contains(lists, l => l.Id == created.Id && string.Equals(l.Title, "Books", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteRemovesTheListAndItsItems()
    {
        using var client = fixture.As("alice");
        var created = await client.CreateListAsync("Chores");
        var list = new Uri($"/lists/{created.Id}", UriKind.Relative);
        using var added = await client.PostAsJsonAsync(new Uri($"/lists/{created.Id}/items", UriKind.Relative), new AddItem.Request("Hoover"), TestContext.Current.CancellationToken);
        added.EnsureSuccessStatusCode();

        using var deleted = await client.DeleteAsync(list, TestContext.Current.CancellationToken);
        using var after = await client.GetAsync(list, TestContext.Current.CancellationToken);
        using var again = await client.DeleteAsync(list, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }
}
