using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace BdeDev.Ownership.Tests;

public sealed class OwnedRowNotFoundHandlerTests
{
    [Fact]
    public async Task ARefusedSaveAnswersNotFoundProblem()
    {
        await using var services = new ServiceCollection().AddOptions().AddProblemDetails().BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        http.Response.Body = new MemoryStream();
        var handler = ActivatorUtilities.CreateInstance<OwnedRowNotFoundHandler>(services);

        var handled = await handler.TryHandleAsync(http, new OwnedRowNotFoundException("refused"), TestContext.Current.CancellationToken);
        http.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(http.Response.Body, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status404NotFound, http.Response.StatusCode);
        Assert.Equal("application/problem+json", http.Response.ContentType);
        Assert.Equal(404, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Not Found", body.RootElement.GetProperty("title").GetString());
        Assert.DoesNotContain("refused", body.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryOtherExceptionPassesOn()
    {
        await using var services = new ServiceCollection().AddOptions().AddProblemDetails().BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        var handler = ActivatorUtilities.CreateInstance<OwnedRowNotFoundHandler>(services);

        var handled = await handler.TryHandleAsync(http, new InvalidOperationException(), TestContext.Current.CancellationToken);

        Assert.False(handled);
        Assert.Equal(StatusCodes.Status200OK, http.Response.StatusCode);
    }
}
