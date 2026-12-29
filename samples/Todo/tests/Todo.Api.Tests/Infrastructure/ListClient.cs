namespace Todo.Api.Tests.Infrastructure;

public static class ListClient
{
    private static readonly Uri _lists = new("/lists", UriKind.Relative);

    public static async Task<CreateList.Response> CreateListAsync(this HttpClient client, string title)
    {
        ArgumentNullException.ThrowIfNull(client);
        using var response = await client.PostAsJsonAsync(_lists, new CreateList.Request(title), TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreateList.Response>(TestContext.Current.CancellationToken))!;
    }

    public static async Task<AddItem.Response> AddItemAsync(this HttpClient client, Guid listId, string title)
    {
        ArgumentNullException.ThrowIfNull(client);
        using var response = await client.PostAsJsonAsync(new Uri($"/lists/{listId}/items", UriKind.Relative), new AddItem.Request(title), TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AddItem.Response>(TestContext.Current.CancellationToken))!;
    }
}
