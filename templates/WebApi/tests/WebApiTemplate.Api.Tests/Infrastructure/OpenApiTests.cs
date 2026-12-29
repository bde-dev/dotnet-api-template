using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;

namespace WebApiTemplate.Api.Tests.Infrastructure;

[Collection(ApiHost.Name)]
public sealed class OpenApiTests(ApiFixture factory)
{
    private static readonly Uri _document = new("/openapi/v1.json", UriKind.Relative);

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/scalar")]
#if jwt
    public async Task DocumentAndUiServeInDevelopmentWithoutAToken(string path)
#else
    public async Task DocumentAndUiServeInDevelopment(string path)
#endif
    {
        using var client = factory.CreateClient();
#if jwt
        client.DefaultRequestHeaders.Authorization = null;
#endif

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/scalar")]
    public async Task DocumentAndUiAreAbsentInProduction(string path)
    {
        using var production = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = production.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

#if jwt
    [Fact]
    public async Task DocumentDeclaresAndRequiresTheBearerScheme()
    {
        using var client = factory.CreateClient();

        var document = await client.GetFromJsonAsync<JsonElement>(_document, TestContext.Current.CancellationToken);

        var scheme = document.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("bearer", scheme.GetProperty("scheme").GetString());
        var me = document.GetProperty("paths").GetProperty("/me").GetProperty("get");
        Assert.Contains(me.GetProperty("security").EnumerateArray(), requirement => requirement.TryGetProperty("Bearer", out _));
    }
#else
    [Fact]
    public async Task DocumentDeclaresNoSecurityScheme()
    {
        using var client = factory.CreateClient();

        var document = await client.GetFromJsonAsync<JsonElement>(_document, TestContext.Current.CancellationToken);

        Assert.False(document.TryGetProperty("components", out var components) && components.TryGetProperty("securitySchemes", out _));
    }
#endif
}
