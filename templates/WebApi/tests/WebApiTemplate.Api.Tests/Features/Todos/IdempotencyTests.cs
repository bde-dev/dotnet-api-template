using System.Net;

namespace WebApiTemplate.Api.Tests.Features.Todos;

[Collection(ApiHost.Name)]
public sealed class IdempotencyTests(ApiFixture fixture) : IAsyncLifetime
{
    private static readonly Uri _todos = new("/todos", UriKind.Relative);

    public async ValueTask InitializeAsync() => await fixture.ResetDatabaseAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task SameKeySameBodyReplaysTheOriginal()
    {
        using var client = fixture.CreateClient();
        var key = Guid.CreateVersion7().ToString();

        using var first = await Post(client, key, "Pay the bill");
        using var second = await Post(client, key, "Pay the bill");
        var created = await first.Content.ReadFromJsonAsync<CreateTodo.Response>(TestContext.Current.CancellationToken);
        var replayed = await second.Content.ReadFromJsonAsync<CreateTodo.Response>(TestContext.Current.CancellationToken);
        var all = await client.GetFromJsonAsync<List<ListTodos.Response>>(_todos, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(created!.Id, replayed!.Id);
        Assert.Single(all!);
    }

    [Fact]
    public async Task AReplayAnswersWhatTheFirstRequestAnswered()
    {
        using var client = fixture.CreateClient();
        var key = Guid.CreateVersion7().ToString();

        using var first = await Post(client, key, "Pay the bill");
        var created = await first.Content.ReadFromJsonAsync<CreateTodo.Response>(TestContext.Current.CancellationToken);
        using var completed = await client.PutAsync(new Uri($"/todos/{created!.Id}/complete", UriKind.Relative), content: null, TestContext.Current.CancellationToken);
        using var second = await Post(client, key, "Pay the bill");
        var replayed = await second.Content.ReadFromJsonAsync<CreateTodo.Response>(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(created, replayed);
    }

    [Theory]
    [InlineData(128, HttpStatusCode.Created)]
    [InlineData(129, HttpStatusCode.BadRequest)]
    public async Task AKeyIsHeldToTheLengthOfItsColumn(int length, HttpStatusCode expected)
    {
        using var client = fixture.CreateClient();

        using var response = await Post(client, new string('k', length), "Pay the bill");

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task SameKeyDifferentBodyConflicts()
    {
        using var client = fixture.CreateClient();
        var key = Guid.CreateVersion7().ToString();

        using var first = await Post(client, key, "Pay the bill");
        using var second = await Post(client, key, "Pay a different bill");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task NoKeyCreatesEveryTime()
    {
        using var client = fixture.CreateClient();

        using var first = await Post(client, key: null, "Walk");
        using var second = await Post(client, key: null, "Walk");
        var all = await client.GetFromJsonAsync<List<ListTodos.Response>>(_todos, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(2, all!.Count);
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string? key, string title)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _todos) { Content = JsonContent.Create(new CreateTodo.Request(title)) };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
