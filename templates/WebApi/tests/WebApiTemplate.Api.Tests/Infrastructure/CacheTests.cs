#if postgres
using System.Data.Common;
#endif
using System.Net;
#if postgres
using Microsoft.EntityFrameworkCore.Diagnostics;
#endif
using Microsoft.Extensions.DependencyInjection;
#if postgres
using Npgsql;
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

#if postgres
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AFillThatAWriteOvertakesLeavesNothingStale(int readsBeforeTheWrite)
    {
        var afterARead = new AfterARead("todos", readsBeforeTheWrite);
        using var host = fixture.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(afterARead))));
        using var client = host.CreateClient();
        using var elsewhere = fixture.CreateClient();
        var created = await CreateAsync(client, "Overtake me");
        var todo = new Uri($"/todos/{created.Id}", UriKind.Relative);
        HttpStatusCode? completed = null;
        afterARead.Do(async () =>
        {
            using var response = await client.PutAsync(new Uri($"/todos/{created.Id}/complete", UriKind.Relative), content: null, TestContext.Current.CancellationToken);
            completed = response.StatusCode;
        });

        _ = await client.GetFromJsonAsync<GetTodo.Response>(todo, TestContext.Current.CancellationToken);
        var after = await client.GetFromJsonAsync<GetTodo.Response>(todo, TestContext.Current.CancellationToken);
        var afterElsewhere = await elsewhere.GetFromJsonAsync<GetTodo.Response>(todo, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, completed);
        Assert.True(after!.IsComplete);
        Assert.True(afterElsewhere!.IsComplete);
    }

#endif
#if valkey
    [Fact]
    public async Task EntriesLandInValkey()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "Shared");
        _ = await client.GetFromJsonAsync<GetTodo.Response>(new Uri($"/todos/{created.Id}", UriKind.Relative), TestContext.Current.CancellationToken);

        await using var valkey = await ConnectionMultiplexer.ConnectAsync(fixture.Valkey.ConnectionString);

        Assert.True(await EventuallyContainsKeyAsync(valkey.GetDatabase(), CacheKey(created.Id)));
    }

#if postgres
    private static string CacheKey(Guid id) => GetTodo.CacheKey(id);
#else
    [Fact]
    public async Task AnotherProcessDoesNotServeATodoItsOwnStoreLacks()
    {
        using var other = fixture.WithWebHostBuilder(_ => { });
        using var client = fixture.CreateClient();
        using var elsewhere = other.CreateClient();
        var created = await CreateAsync(client, "Mine alone");
        var todo = new Uri($"/todos/{created.Id}", UriKind.Relative);
        _ = await client.GetFromJsonAsync<GetTodo.Response>(todo, TestContext.Current.CancellationToken);
        await using var valkey = await ConnectionMultiplexer.ConnectAsync(fixture.Valkey.ConnectionString);
        Assert.True(await EventuallyContainsKeyAsync(valkey.GetDatabase(), CacheKey(created.Id)));

        using var response = await elsewhere.GetAsync(todo, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private string CacheKey(Guid id) => GetTodo.CacheKey(fixture.Services.GetRequiredService<TodoStore>(), id);
#endif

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
#if postgres

    private sealed class AfterARead(string table, int reads) : DbCommandInterceptor
    {
        private Func<Task>? _write;
        private int _seen;

        public void Do(Func<Task> write) => _write = write;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (_write is { } write
                && command.CommandText.Contains($"FROM {table} ", StringComparison.Ordinal)
                && Interlocked.Increment(ref _seen) == reads)
            {
                await write();
            }

            return result;
        }
    }
#endif
}
