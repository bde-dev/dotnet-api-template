using System.Net;
using Npgsql;

namespace Todo.Api.Tests.Features.Users;

[Collection(ApiHost.Name)]
public sealed class ProvisioningTests(ApiFixture fixture)
{
    [Fact]
    public async Task FirstAuthenticatedRequestProvisionsTheCallerOnce()
    {
        var subject = $"fresh-{Guid.CreateVersion7()}";
        using var client = fixture.As(subject, "Fresh Person");
        var lists = new Uri("/lists", UriKind.Relative);

        var before = await CountAsync(subject);
        using var first = await client.GetAsync(lists, TestContext.Current.CancellationToken);
        var (afterFirst, displayName) = await ReadAsync(subject);
        using var second = await client.GetAsync(lists, TestContext.Current.CancellationToken);
        var afterSecond = await CountAsync(subject);

        Assert.Equal(0, before);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(1, afterFirst);
        Assert.Equal("Fresh Person", displayName);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, afterSecond);
    }

    private async Task<long> CountAsync(string subject)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM users WHERE subject = @subject", connection);
        command.Parameters.AddWithValue("subject", subject);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private async Task<(long Count, string? DisplayName)> ReadAsync(string subject)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*), min(display_name) FROM users WHERE subject = @subject", connection);
        command.Parameters.AddWithValue("subject", subject);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await reader.ReadAsync(TestContext.Current.CancellationToken);
        return (reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }
}
