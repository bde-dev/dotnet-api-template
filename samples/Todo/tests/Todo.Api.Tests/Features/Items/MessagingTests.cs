using System.Net;
using Wolverine.Tracking;

namespace Todo.Api.Tests.Features.Items;

[Collection(ApiHost.Name)]
public sealed class MessagingTests(ApiFixture fixture)
{
    [Fact]
    public async Task ACompletedItemIsHandled()
    {
        using var alice = fixture.As("alice");
        var list = await alice.CreateListAsync("Groceries");
        var item = await alice.AddItemAsync(list.Id, "Eggs");

        var session = await TrackEveryMessageOnTheSharedHostAsync(async () =>
        {
            using var response = await alice.PutAsync(new Uri($"/lists/{list.Id}/items/{item.Id}/complete", UriKind.Relative), content: null, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        });

        Assert.Single(session.Executed.MessagesOf<ItemCompleted>(), m => m.ItemId == item.Id);
    }

    [Fact]
    public async Task AStrangersAttemptSendsNothing()
    {
        using var alice = fixture.As("alice");
        using var bob = fixture.As("bob");
        var list = await alice.CreateListAsync("Groceries");
        var item = await alice.AddItemAsync(list.Id, "Eggs");

        var session = await TrackEveryMessageOnTheSharedHostAsync(async () =>
        {
            using var response = await bob.PutAsync(new Uri($"/lists/{list.Id}/items/{item.Id}/complete", UriKind.Relative), content: null, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        });

        Assert.DoesNotContain(session.Sent.MessagesOf<ItemCompleted>(), m => m.ItemId == item.Id);
        Assert.DoesNotContain(session.Executed.MessagesOf<ItemCompleted>(), m => m.ItemId == item.Id);
    }

    private Task<ITrackedSession> TrackEveryMessageOnTheSharedHostAsync(Func<Task> request) =>
        fixture.Services.TrackActivity()
            .Timeout(TimeSpan.FromSeconds(30))
            .IncludeExternalTransports()
            .ExecuteAndWaitAsync(_ => request());
}
