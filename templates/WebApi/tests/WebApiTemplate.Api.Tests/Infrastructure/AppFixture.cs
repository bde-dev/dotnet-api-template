#if jwt
using BdeDev.Testing.Jwt;
#endif
#if valkey
using BdeDev.Testing.Valkey;
#endif
using Microsoft.AspNetCore.Hosting;

namespace WebApiTemplate.Api.Tests.Infrastructure;

#if postgres
public sealed class AppFixture : BdeDev.Testing.Postgres.PostgresApiFixture<Program>
#else
public sealed class AppFixture : BdeDev.Testing.ApiFixture<Program>
#endif
{
#if jwt
    public const string DefaultSubject = "test-user";

    public TestJwtIssuer Jwt { get; } = new();

#endif
#if valkey
    public ValkeyContainer Valkey { get; } = new();

    protected override async ValueTask StartDependenciesAsync()
    {
        await base.StartDependenciesAsync();
        await Valkey.StartAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Valkey.DisposeAsync();
        GC.SuppressFinalize(this);
    }

#endif
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
#if jwt
        builder.UseTestJwt(Jwt);
#endif
#if valkey
        builder.UseValkey(Valkey);
#endif
    }
#if jwt

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.UseBearer(Jwt.CreateToken(DefaultSubject));
    }
#endif
}
