using System.Net;
using Wolverine.Tracking;

namespace WebApiTemplate.Api.Tests.Features.Todos;

[Collection(ApiHost.Name)]
public sealed class MessagingTests(ApiFixture fixture) : IAsyncLifetime
{
    private static readonly Uri _todos = new("/todos", UriKind.Relative);

    public async ValueTask InitializeAsync() => await fixture.ResetDatabaseAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task ACommittedCreateIsHandled()
    {
        using var client = fixture.CreateClient();
        var uniqueTitle = $"Ship {Guid.CreateVersion7()}";

        var session = await RunAndAwaitCausedMessages(async () =>
        {
            using var response = await Post(client, key: null, uniqueTitle);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        });

        Assert.Single(session.Executed.MessagesOf<TodoCreated>(), m => string.Equals(m.Title, uniqueTitle, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARolledBackCreateSendsNothing()
    {
        using var client = fixture.CreateClient();
        var key = Guid.CreateVersion7().ToString();
        var uniqueRejectedTitle = $"Different {Guid.CreateVersion7()}";
        _ = await RunAndAwaitCausedMessages(async () =>
        {
            using var first = await Post(client, key, "Pay the bill");
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        });

        var session = await RunAndAwaitCausedMessages(async () =>
        {
            using var second = await Post(client, key, uniqueRejectedTitle);
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        });

        Assert.DoesNotContain(session.Sent.MessagesOf<TodoCreated>(), m => string.Equals(m.Title, uniqueRejectedTitle, StringComparison.Ordinal));
        Assert.DoesNotContain(session.Executed.MessagesOf<TodoCreated>(), m => string.Equals(m.Title, uniqueRejectedTitle, StringComparison.Ordinal));
    }

    private Task<ITrackedSession> RunAndAwaitCausedMessages(Func<Task> request) =>
        fixture.Services.TrackActivity()
            .Timeout(TimeSpan.FromSeconds(30))
            .IncludeExternalTransports()
            .ExecuteAndWaitAsync(_ => request());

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
