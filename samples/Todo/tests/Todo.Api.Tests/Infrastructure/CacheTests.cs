using System.Net;
using Npgsql;
using StackExchange.Redis;

namespace Todo.Api.Tests.Infrastructure;

[Collection(ApiHost.Name)]
public sealed class CacheTests(ApiFixture fixture)
{
    [Fact]
    public async Task ReadsAreServedFromTheCacheUntilTheWriteSliceInvalidates()
    {
        using var client = fixture.As("alice");
        var created = await client.CreateListAsync("Cached");
        var list = new Uri($"/lists/{created.Id}", UriKind.Relative);

        var first = await client.GetFromJsonAsync<GetList.Response>(list, TestContext.Current.CancellationToken);
        await RenameOutsideTheEndpointAsync(created.Id, "Renamed");
        var stale = await client.GetFromJsonAsync<GetList.Response>(list, TestContext.Current.CancellationToken);
        await client.AddItemAsync(created.Id, "Milk");
        var fresh = await client.GetFromJsonAsync<GetList.Response>(list, TestContext.Current.CancellationToken);

        Assert.Equal("Cached", first!.Title);
        Assert.Equal("Cached", stale!.Title);
        Assert.Equal("Renamed", fresh!.Title);
        Assert.Contains(fresh.Items, i => string.Equals(i.Title, "Milk", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CachedListsStayWithTheirOwner()
    {
        using var alice = fixture.As("alice");
        using var bob = fixture.As("bob");
        var created = await alice.CreateListAsync("Alice's, cached");
        var list = new Uri($"/lists/{created.Id}", UriKind.Relative);

        using var warmed = await alice.GetAsync(list, TestContext.Current.CancellationToken);
        using var byBob = await bob.GetAsync(list, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, warmed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, byBob.StatusCode);
    }

    [Fact]
    public async Task EntriesLandInValkey()
    {
        using var client = fixture.As("alice");
        var created = await client.CreateListAsync("Shared");
        _ = await client.GetFromJsonAsync<GetList.Response>(new Uri($"/lists/{created.Id}", UriKind.Relative), TestContext.Current.CancellationToken);
        var ownerId = await OwnerIdAsync("alice");

        await using var valkey = await ConnectionMultiplexer.ConnectAsync(fixture.Valkey.ConnectionString);

        Assert.True(await LandsAfterTheResponseWithinFiveSecondsAsync(valkey.GetDatabase(), GetList.CacheKey(ownerId, created.Id)));
    }

    private static async Task<bool> LandsAfterTheResponseWithinFiveSecondsAsync(IDatabase database, string key)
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

    private async Task RenameOutsideTheEndpointAsync(Guid listId, string title)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("UPDATE todo_lists SET title = @title WHERE id = @id", connection);
        command.Parameters.AddWithValue("title", title);
        command.Parameters.AddWithValue("id", listId);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private async Task<Guid> OwnerIdAsync(string subject)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("SELECT id FROM users WHERE subject = @subject", connection);
        command.Parameters.AddWithValue("subject", subject);
        return (Guid)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }
}
