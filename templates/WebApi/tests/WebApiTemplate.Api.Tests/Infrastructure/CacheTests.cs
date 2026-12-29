using System.Net;
#if postgres
using Npgsql;
#else
using Microsoft.Extensions.DependencyInjection;
#endif
#if valkey
using StackExchange.Redis;
#endif

namespace WebApiTemplate.Api.Tests.Infrastructure;

[Collection(ApiHost.Name)]
public sealed class CacheTests(ApiFixture fixture)
{
    [Fact]
    public async Task ReadsAreServedFromTheCacheUntilTheWriteSliceInvalidates()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "Cache me");
        var todo = new Uri($"/todos/{created.Id}", UriKind.Relative);

        var first = await client.GetFromJsonAsync<GetTodo.Response>(todo, TestContext.Current.CancellationToken);
        await CompleteOutsideTheEndpointAsync(created.Id);
        var stale = await client.GetFromJsonAsync<GetTodo.Response>(todo, TestContext.Current.CancellationToken);
        using var completed = await client.PutAsync(new Uri($"/todos/{created.Id}/complete", UriKind.Relative), content: null, TestContext.Current.CancellationToken);
        var fresh = await client.GetFromJsonAsync<GetTodo.Response>(todo, TestContext.Current.CancellationToken);

        Assert.False(first!.IsComplete);
        Assert.False(stale!.IsComplete);
        Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
        Assert.True(fresh!.IsComplete);
    }

#if valkey
    [Fact]
    public async Task EntriesLandInValkey()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "Shared");
        _ = await client.GetFromJsonAsync<GetTodo.Response>(new Uri($"/todos/{created.Id}", UriKind.Relative), TestContext.Current.CancellationToken);

        await using var valkey = await ConnectionMultiplexer.ConnectAsync(fixture.Valkey.ConnectionString);

        Assert.True(await EventuallyContainsKeyAsync(valkey.GetDatabase(), GetTodo.CacheKey(created.Id)));
    }

    private static async Task<bool> EventuallyContainsKeyAsync(IDatabase database, string key)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (await database.KeyExistsAsync(key))
            {
                return true;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        return false;
    }

#endif
    private async Task CompleteOutsideTheEndpointAsync(Guid id)
    {
#if postgres
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("UPDATE todos SET is_complete = true WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", id);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
#else
        Assert.True(fixture.Services.GetRequiredService<TodoStore>().CompleteIfExists(id));
        await Task.CompletedTask;
#endif
    }

    private static async Task<CreateTodo.Response> CreateAsync(HttpClient client, string title)
    {
        using var response = await client.PostAsJsonAsync(new Uri("/todos", UriKind.Relative), new CreateTodo.Request(title), TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreateTodo.Response>(TestContext.Current.CancellationToken))!;
    }
}
