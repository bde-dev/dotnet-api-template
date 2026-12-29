namespace BdeDev.Api.Tests.Infrastructure;

public static class Floor
{
    public const string MaxBody = "HttpFloor__MaxRequestBodyBytes";
    public const string PerSubject = "HttpFloor__RequestsPerMinutePerSubject";
    public const string PerAddress = "HttpFloor__RequestsPerMinutePerAddress";
    public const string TrustedProxies = "HttpFloor__TrustedProxies";
    public const string Hsts = "Strict-Transport-Security";
    public const string ProblemJson = "application/problem+json";

    private static readonly string[] _namesTheServer = ["Server", "X-Powered-By", "X-AspNet-Version", "X-AspNetMvc-Version", "Via"];

    public static void AssertHeaders(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        Assert.Equal("no-store", Single(response, "Cache-Control"));
        Assert.Equal("frame-ancestors 'none'", Single(response, "Content-Security-Policy"));
        Assert.Equal("nosniff", Single(response, "X-Content-Type-Options"));
        Assert.Equal("no-referrer", Single(response, "Referrer-Policy"));
        Assert.All(Single(response, "Permissions-Policy").Split(", "), feature => Assert.Matches("^[a-z-]+=\\(\\)$", feature));
        Assert.DoesNotContain(response.Headers, header => header.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(response.Headers, header => _namesTheServer.Contains(header.Key, StringComparer.OrdinalIgnoreCase));
    }

    public static void AssertProblem(HttpStatusCode expected, HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
    }

    public static async Task<HttpStatusCode[]> StatusesAsync(HttpClient client, string path, int requests)
    {
        ArgumentNullException.ThrowIfNull(client);
        var statuses = new HttpStatusCode[requests];
        for (var i = 0; i < requests; i++)
        {
            using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
            statuses[i] = response.StatusCode;
        }

        return statuses;
    }

    public static Task<HttpResponseMessage> PostNoteAsync(HttpClient client, int bodyBytes, string path = "/notes", bool chunked = false)
    {
        ArgumentNullException.ThrowIfNull(client);
        const string opening = "{\"text\":\"";
        const string closing = "\"}";
        var body = opening + new string('a', bodyBytes - opening.Length - closing.Length) + closing;
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Version = client.DefaultRequestVersion,
            VersionPolicy = client.DefaultVersionPolicy,
            Content = new StringContent(body, new System.Net.Http.Headers.MediaTypeHeaderValue("application/json")),
        };
        if (chunked && client.DefaultRequestVersion == HttpVersion.Version11)
        {
            request.Headers.TransferEncodingChunked = true;
        }
        else if (chunked)
        {
            request.Content.Headers.ContentLength = null;
        }

        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string Single(HttpResponseMessage response, string name) =>
        Assert.Single(Assert.Contains(name, response.Headers.ToDictionary(header => header.Key, header => header.Value, StringComparer.OrdinalIgnoreCase)));
}
