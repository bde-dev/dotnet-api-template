using System.Diagnostics;
using System.Text.Json;

namespace BdeDev.Api.Tests;

public sealed class EverySymbolStampTests(EverySymbolStamp stamp) : IClassFixture<EverySymbolStamp>
{
    private static readonly Uri _todos = new("/todos", UriKind.Relative);
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task FloorKeepsTokenBoundary()
    {
        using var anonymous = stamp.CreateClient();
        using var signed = stamp.ClientOf("alice");
        using var stranger = stamp.CreateClient();
        stranger.UseBearer(new TestJwtIssuer().CreateToken("alice"));

        using var challenged = await GetAsync(anonymous, "/todos");
        using var accepted = await GetAsync(signed, "/todos");
        using var refused = await GetAsync(stranger, "/todos");
        using var live = await GetAsync(anonymous, "/health/live");
        using var ready = await GetAsync(anonymous, "/health/ready");
        var me = await signed.GetFromJsonAsync<JsonElement>(new Uri("/me", UriKind.Relative), TestContext.Current.CancellationToken);

        Floor.AssertProblem(HttpStatusCode.Unauthorized, challenged);
        Assert.Contains(challenged.Headers.WwwAuthenticate, challenge => string.Equals(challenge.Scheme, "Bearer", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("alice", me.GetProperty("subject").GetString());
        Assert.All([challenged, accepted, refused, live, ready], Floor.AssertHeaders);
    }

    [Fact]
    public async Task FloorKeepsDefaultSlice()
    {
        using var client = stamp.ClientOf("bob");

        using var created = await client.PostAsJsonAsync(_todos, new { title = "Behind the floor" }, TestContext.Current.CancellationToken);
        var todo = await created.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var id = todo.GetProperty("id").GetGuid();
        using var invalid = await client.PostAsJsonAsync(_todos, new { title = "" }, TestContext.Current.CancellationToken);
        var problem = await invalid.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        using var unknown = await GetAsync(client, $"/todos/{Guid.CreateVersion7()}");
        using var completed = await client.PutAsync(new Uri($"/todos/{id}/complete", UriKind.Relative), content: null, TestContext.Current.CancellationToken);
        using var completedAgain = await client.PutAsync(new Uri($"/todos/{id}/complete", UriKind.Relative), content: null, TestContext.Current.CancellationToken);
        var list = await client.GetFromJsonAsync<JsonElement>(_todos, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"/todos/{id}", created.Headers.Location?.AbsolutePath);
        Floor.AssertProblem(HttpStatusCode.BadRequest, invalid);
        Assert.True(problem.GetProperty("errors").TryGetProperty("Title", out _));
        Floor.AssertProblem(HttpStatusCode.NotFound, unknown);
        Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, completedAgain.StatusCode);
        Assert.Contains(list.EnumerateArray(), item => item.GetProperty("id").GetGuid() == id);
        Assert.All([created, invalid, unknown, completed, completedAgain], Floor.AssertHeaders);
    }

    [Fact]
    public async Task FloorKeepsThreeSignals()
    {
        const string methodNoOtherTestSends = "PATCH";
        var trace = ActivityTraceId.CreateRandom();
        using var client = stamp.ClientWithNoSpanOfItsOwn("carol");
        Assert.False(stamp.Signals.Holds("metrics", methodNoOtherTestSends), "another test's request already carries the method this one is told apart by");

        using var traced = new HttpRequestMessage(HttpMethod.Get, new Uri("/me", UriKind.Relative));
        traced.Headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");
        using var answered = await client.SendAsync(traced, TestContext.Current.CancellationToken);
        using var measured = await client.PatchAsync(new Uri("/me", UriKind.Relative), content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, answered.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, measured.StatusCode);
        Assert.True(await EventuallyHoldsAsync("traces", EverySymbolStamp.ServiceName, OtlpSignals.AsSent(trace)), "no span of the request arrived");
        Assert.True(await EventuallyHoldsAsync("logs", EverySymbolStamp.ServiceName, OtlpSignals.AsSent(trace)), "no log of the request arrived");
        Assert.True(await EventuallyHoldsAsync("metrics", EverySymbolStamp.ServiceName, "http.server.request.duration", methodNoOtherTestSends), "no metric of the request arrived");
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path) =>
        client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

    private async Task<bool> EventuallyHoldsAsync(string signal, params string[] texts)
    {
        var deadline = DateTime.UtcNow + _wait;
        while (!stamp.Signals.Holds(signal, texts) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        return stamp.Signals.Holds(signal, texts);
    }
}
