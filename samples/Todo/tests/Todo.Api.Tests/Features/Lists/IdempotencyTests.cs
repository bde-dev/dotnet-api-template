using System.Net;
using Npgsql;

namespace Todo.Api.Tests.Features.Lists;

[Collection(ApiHost.Name)]
public sealed class IdempotencyTests(ApiFixture fixture) : IAsyncLifetime
{
    private static readonly Uri _lists = new("/lists", UriKind.Relative);

    public async ValueTask InitializeAsync() => await fixture.ResetDatabaseAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task SameKeySameBodyReplaysTheOriginal()
    {
        using var client = fixture.As("alice");
        var key = Guid.CreateVersion7().ToString();

        using var first = await Post(client, key, "Pay the bills");
        using var second = await Post(client, key, "Pay the bills");
        var created = await first.Content.ReadFromJsonAsync<CreateList.Response>(TestContext.Current.CancellationToken);
        var replayed = await second.Content.ReadFromJsonAsync<CreateList.Response>(TestContext.Current.CancellationToken);
        var all = await client.GetFromJsonAsync<List<ListLists.Response>>(_lists, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(created!.Id, replayed!.Id);
        Assert.Single(all!);
    }

    [Fact]
    public async Task AReplayAnswersWhatTheFirstRequestAnswered()
    {
        using var client = fixture.As("alice");
        var key = Guid.CreateVersion7().ToString();

        using var first = await Post(client, key, "Pay the bills");
        var created = await first.Content.ReadFromJsonAsync<CreateList.Response>(TestContext.Current.CancellationToken);
        await RenameOutsideTheEndpointAsync(created!.Id, "Renamed");
        using var second = await Post(client, key, "Pay the bills");
        var replayed = await second.Content.ReadFromJsonAsync<CreateList.Response>(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(created, replayed);
    }

    [Theory]
    [InlineData(128, HttpStatusCode.Created)]
    [InlineData(129, HttpStatusCode.BadRequest)]
    public async Task AKeyIsHeldToTheLengthOfItsColumn(int length, HttpStatusCode expected)
    {
        using var client = fixture.As("alice");

        using var response = await Post(client, new string('k', length), "Pay the bill");

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task SameKeyDifferentBodyConflicts()
    {
        using var client = fixture.As("alice");
        var key = Guid.CreateVersion7().ToString();

        using var first = await Post(client, key, "Pay the bills");
        using var second = await Post(client, key, "Pay different bills");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task AnotherCallersKeyConflictsEvenWithTheSameBody()
    {
        using var alice = fixture.As("alice");
        using var bob = fixture.As("bob");
        var key = Guid.CreateVersion7().ToString();

        using var first = await Post(alice, key, "Pay the bills");
        using var second = await Post(bob, key, "Pay the bills");
        var bobsLists = await bob.GetFromJsonAsync<List<ListLists.Response>>(_lists, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
        Assert.Empty(bobsLists!);
    }

    [Fact]
    public async Task NoKeyCreatesEveryTime()
    {
        using var client = fixture.As("alice");

        using var first = await Post(client, key: null, "Walk");
        using var second = await Post(client, key: null, "Walk");
        var all = await client.GetFromJsonAsync<List<ListLists.Response>>(_lists, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(2, all!.Count);
    }

    private async Task RenameOutsideTheEndpointAsync(Guid listId, string title)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("UPDATE todo_lists SET title = @title WHERE id = @id", connection);
        command.Parameters.AddWithValue("title", title);
        command.Parameters.AddWithValue("id", listId);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string? key, string title)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _lists) { Content = JsonContent.Create(new CreateList.Request(title)) };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
