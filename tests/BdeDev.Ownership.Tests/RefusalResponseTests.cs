using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BdeDev.Ownership.Tests;

public sealed class RefusalResponseTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("*/*")]
    [InlineData("application/json")]
    [InlineData("application/problem+json")]
    [InlineData("text/plain")]
    [InlineData("text/html")]
    [InlineData("image/png")]
    public async Task ARefusedSaveAnswersExactlyLikeAMissingRowWhateverTheCallerAccepts(string? accept)
    {
        await using var app = await StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        var missing = await AnswerAsync(client, "/missing", accept);
        var refused = await AnswerAsync(client, "/refused", accept);

        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
        Assert.Equal(missing, refused);
    }

    private static async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<OwnedRowNotFoundHandler>();
        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.MapGet("/missing", () => TypedResults.NotFound());
        app.MapGet("/refused", IResult () => throw new OwnedRowNotFoundException("refused"));
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static async Task<Answer> AnswerAsync(HttpClient client, string path, string? accept)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (accept is not null)
        {
            request.Headers.Add("Accept", accept);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return new Answer(response.StatusCode, mediaType, WithoutTraceId(mediaType, body));
    }

    private static string WithoutTraceId(string? mediaType, string body)
    {
        if (!string.Equals(mediaType, "application/problem+json", StringComparison.Ordinal))
        {
            return body;
        }

        using var problem = JsonDocument.Parse(body);
        return string.Join('\n', problem.RootElement.EnumerateObject()
            .Where(p => !string.Equals(p.Name, "traceId", StringComparison.Ordinal))
            .Select(p => $"{p.Name}={p.Value.GetRawText()}"));
    }

    private sealed record Answer(HttpStatusCode Status, string? MediaType, string Body);
}
