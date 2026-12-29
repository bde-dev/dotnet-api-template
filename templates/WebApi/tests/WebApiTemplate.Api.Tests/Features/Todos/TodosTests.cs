using System.Net;
using Microsoft.AspNetCore.Mvc;

namespace WebApiTemplate.Api.Tests.Features.Todos;

[Collection(ApiHost.Name)]
public sealed class TodosTests(ApiFixture factory)
{
    private static readonly Uri _todos = new("/todos", UriKind.Relative);

    [Fact]
    public async Task CreateWithTitleReturnsCreatedWithLocation()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(_todos, new CreateTodo.Request("Write the tests"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CreateTodo.Response>(TestContext.Current.CancellationToken);
        Assert.NotNull(body);
        Assert.Equal($"/todos/{body.Id}", response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task CreateWithEmptyTitleReturnsValidationProblem()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(_todos, new CreateTodo.Request(""), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestContext.Current.CancellationToken);
        Assert.NotNull(problem);
        Assert.Contains("Title", problem.Errors.Keys, StringComparer.Ordinal);
    }

    [Fact]
    public async Task GetUnknownReturnsNotFoundProblem()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri($"/todos/{Guid.CreateVersion7()}", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task CompleteIsIdempotent()
    {
        using var client = factory.CreateClient();
        var created = await CreateAsync(client, "Complete me");
        var complete = new Uri($"/todos/{created.Id}/complete", UriKind.Relative);

        using var first = await client.PutAsync(complete, content: null, TestContext.Current.CancellationToken);
        using var second = await client.PutAsync(complete, content: null, TestContext.Current.CancellationToken);
        var after = await client.GetFromJsonAsync<GetTodo.Response>(new Uri($"/todos/{created.Id}", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.True(after?.IsComplete);
    }

    [Fact]
    public async Task ListContainsCreatedTodo()
    {
        using var client = factory.CreateClient();
        var created = await CreateAsync(client, "List me");

        var todos = await client.GetFromJsonAsync<List<ListTodos.Response>>(_todos, TestContext.Current.CancellationToken);

        Assert.NotNull(todos);
        Assert.Contains(todos, t => t.Id == created.Id && string.Equals(t.Title, "List me", StringComparison.Ordinal));
    }

    private static async Task<CreateTodo.Response> CreateAsync(HttpClient client, string title)
    {
        using var response = await client.PostAsJsonAsync(_todos, new CreateTodo.Request(title), TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreateTodo.Response>(TestContext.Current.CancellationToken))!;
    }
}
