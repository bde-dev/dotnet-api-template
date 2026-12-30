namespace BdeDev.Api.Tests;

public sealed class BodySizeTests
{
    [Theory]
    [InlineData("Production", "/notes", false, false)]
    [InlineData("Production", "/notes", true, false)]
    [InlineData("Production", "/notes", false, true)]
    [InlineData("Production", "/notes", true, true)]
    [InlineData("Production", "/ignores-its-body", false, false)]
    [InlineData("Development", "/notes", false, false)]
    [InlineData("Development", "/notes", true, false)]
    public async Task ABodyOverTheCapAnswers413ProblemJsonAndNeverReachesTheHandler(string environment, string path, bool chunked, bool http2)
    {
        await using var host = await FloorHost.StartAsync(environment, Tokens.None, $"{Floor.MaxBody}=64");
        using var client = host.Client(http2: http2);

        using var response = await Floor.PostNoteAsync(client, bodyBytes: 65, path, chunked);

        Floor.AssertProblem(HttpStatusCode.RequestEntityTooLarge, response);
        Assert.Equal(0, host.NotesHandled);
    }

    [Theory]
    [InlineData(64, false)]
    [InlineData(40, true)]
    [InlineData(64, false, true)]
    [InlineData(64, true, true)]
    public async Task ABodyWithinTheCapReachesTheHandler(int bodyBytes, bool chunked, bool http2 = false)
    {
        await using var host = await FloorHost.StartAsync($"{Floor.MaxBody}=64");
        using var client = host.Client(http2: http2);

        using var response = await Floor.PostNoteAsync(client, bodyBytes, chunked: chunked);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, host.NotesHandled);
    }

    [Theory]
    [InlineData(FloorHost.RaisedBodyLimit, HttpStatusCode.OK)]
    [InlineData(FloorHost.RaisedBodyLimit + 1, HttpStatusCode.RequestEntityTooLarge)]
    public async Task AnEndpointsOwnLimitReplacesTheCap(int bodyBytes, HttpStatusCode expected)
    {
        await using var host = await FloorHost.StartAsync($"{Floor.MaxBody}=64");
        using var client = host.Client();

        using var response = await Floor.PostNoteAsync(client, bodyBytes, "/notes/large");

        Assert.Equal(expected, response.StatusCode);
    }
}
