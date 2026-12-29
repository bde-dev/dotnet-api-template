using BdeDev.Testing.Jwt;
using BdeDev.Testing.Valkey;
using Microsoft.AspNetCore.Hosting;

namespace Todo.Api.Tests.Infrastructure;

public sealed class AppFixture : BdeDev.Testing.Postgres.PostgresApiFixture<Program>
{
    public const string DefaultSubject = "test-user";

    public TestJwtIssuer Jwt { get; } = new();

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

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseTestJwt(Jwt);
        builder.UseValkey(Valkey);
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.UseBearer(Jwt.CreateToken(DefaultSubject));
    }
}
