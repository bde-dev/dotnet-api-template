using System.Net;

namespace WebApiTemplate.Api.Tests.Infrastructure;

[Collection(ApiHost.Name)]
public sealed class FloorTests(ApiFixture factory)
{
    private static readonly Uri _todos = new("/todos", UriKind.Relative);

    [Fact]
    public async Task TheFloorLimitsACallerButNeverAHealthProbe()
    {
        using var limited = factory.WithWebHostBuilder(builder => builder
            .UseSetting("HttpFloor:RequestsPerMinutePerSubject", "1")
            .UseSetting("HttpFloor:RequestsPerMinutePerAddress", "1"));
        using var client = limited.CreateClient();

        using var first = await client.GetAsync(_todos, TestContext.Current.CancellationToken);
        using var second = await client.GetAsync(_todos, TestContext.Current.CancellationToken);
        using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task TheFloorRefusesAnOversizedBody()
    {
        using var capped = factory.WithWebHostBuilder(builder => builder.UseSetting("HttpFloor:MaxRequestBodyBytes", "16"));
        using var client = capped.CreateClient();
        using var content = new StringContent("longer than the sixteen byte cap", new System.Net.Http.Headers.MediaTypeHeaderValue("application/json"));

        using var response = await client.PostAsync(_todos, content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task TheFloorMarksEveryAnswerUncacheable()
    {
        using var client = factory.CreateClient();

        using var found = await client.GetAsync(_todos, TestContext.Current.CancellationToken);
        using var unmapped = await client.GetAsync(new Uri("/no-such-route", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.True(found.Headers.CacheControl?.NoStore);
        Assert.True(unmapped.Headers.CacheControl?.NoStore);
    }
}
